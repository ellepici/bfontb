using Bfontb.Models;

namespace Bfontb.Services;

/// <summary>
/// Carica i font nel browser solo quando servono, al massimo 6 alla volta (con iCloud ogni lettura può scaricare il file).
/// <para>
/// Le richieste non vengono servite in ordine di arrivo: prima i testi già sullo schermo, poi quelli che stanno per
/// arrivarci. Chi esce dalla zona vicina allo schermo prima di partire viene tolto dalla coda, così scorrendo veloce
/// non si accumulano centinaia di font che nessuno sta più guardando.
/// </para>
/// <para>
/// Mentre si trascina la barra di scorrimento le righe passano sullo schermo per pochi istanti: un font parte solo
/// se la sua riga resta vicina allo schermo per <see cref="Settle"/>. Se una riga esce mentre il suo font si sta già
/// caricando, il posto torna libero subito (il file finisce di arrivare per conto suo) e passa avanti chi è sullo schermo adesso.
/// </para>
/// <para>
/// I font caricati restano nel browser, ma non tutti per sempre: oltre <see cref="MaxBytes"/> o <see cref="MaxFaces"/> si tolgono
/// quelli che nessuno mostra da più tempo (con migliaia di stili, scorrendo a lungo, Safari finiva la memoria e ricaricava la pagina).
/// Chi mostra uno stile lo tiene (<see cref="Hold"/>) e lo lascia (<see cref="Release"/>) quando non lo mostra più; uno stile tolto
/// torna com'era prima di caricarsi, e si ricarica quando il suo testo torna vicino allo schermo.
/// </para>
/// </summary>
public sealed class FontLoader(BrowserBridge bridge)
{
    /// <summary>Priorità di una richiesta: più alta, prima parte.</summary>
    public const int Near = 0, OnScreen = 1, Asked = 2;

    private const int Slots = 6;

    /// <summary>Posti che i font vicini allo schermo (ma non visibili) lasciano sempre liberi per quelli sullo schermo.</summary>
    private const int Reserved = 2;

    /// <summary>Quanti caricamenti abbandonati possono finire per conto loro, oltre ai 6 posti.</summary>
    private const int MaxAbandoned = 12;

    /// <summary>Quanto una riga deve restare vicina allo schermo prima che il suo font parta.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);

    private sealed class Job(FontStyle style)
    {
        public FontStyle Style { get; } = style;
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Priority;
        public long Order;
        public bool Started;
        public int RunningAs;
        public bool Abandoned;
        public bool Full;
        public int Generation;
        public DateTime Requested = DateTime.UtcNow;
    }

    private readonly Dictionary<int, Job> _jobs = [];

    // ---- memoria: i font caricati, dal più recente (in testa) a quello che nessuno mostra da più tempo (in coda) ----

    /// <summary>Quanti byte di file di font restano caricati nel browser prima di cominciare a togliere i meno recenti.</summary>
    public const long MaxBytes = 192L * 1024 * 1024;

    /// <summary>Quanti font restano caricati al massimo, anche se sono piccoli.</summary>
    public const int MaxFaces = 1000;

    private readonly LinkedList<FontStyle> _recent = new();
    private readonly Dictionary<int, (LinkedListNode<FontStyle> Node, long Bytes)> _faces = [];
    private readonly Dictionary<int, int> _holds = [];
    private long _bytes;
    private int _generation;   // cresce a ogni cartella aperta: un font che arriva dopo, della cartella di prima, si butta

    /// <summary>Quanti font sono caricati nel browser, e quanto pesano i loro file.</summary>
    public int LoadedFaces => _faces.Count;
    public long LoadedBytes => _bytes;

    /// <summary>Un componente mostra questo stile: finché lo tiene, il suo font non si toglie dalla memoria.</summary>
    public void Hold(FontStyle st)
    {
        if (st.IsDemo) return;
        _holds[st.Id] = _holds.GetValueOrDefault(st.Id) + 1;
        Touch(st);
    }

    /// <summary>Il componente non mostra più lo stile: da adesso è tra quelli che si possono togliere, per ultimo.</summary>
    public void Release(FontStyle st)
    {
        if (st.IsDemo || !_holds.TryGetValue(st.Id, out var n)) return;
        if (n <= 1) _holds.Remove(st.Id); else _holds[st.Id] = n - 1;
        Touch(st);
    }

    private void Touch(FontStyle st)
    {
        if (!_faces.TryGetValue(st.Id, out var face) || face.Node.List is null || ReferenceEquals(_recent.First, face.Node)) return;
        _recent.Remove(face.Node);
        _recent.AddFirst(face.Node);
    }

    /// <summary>Un font appena caricato: entra tra i recenti e, se la memoria è oltre il tetto, escono i più vecchi.</summary>
    private void Keep(FontStyle st, long bytes)
    {
        if (_faces.ContainsKey(st.Id)) return;
        _faces[st.Id] = (_recent.AddFirst(st), bytes);
        _bytes += bytes;
        Trim();
    }

    /// <summary>Toglie i font che nessuno mostra da più tempo, finché si torna sotto il tetto (quelli tenuti o in lettura restano).</summary>
    private void Trim()
    {
        var node = _recent.Last;
        while (node is not null && (_bytes > MaxBytes || _faces.Count > MaxFaces))
        {
            var older = node.Previous;
            var st = node.Value;
            if (!_holds.ContainsKey(st.Id) && !_jobs.ContainsKey(st.Id)) Evict(st);
            node = older;
        }
    }

    private void Evict(FontStyle st)
    {
        if (!_faces.Remove(st.Id, out var face)) return;
        _recent.Remove(face.Node);
        _bytes -= face.Bytes;
        var name = st.FaceName;
        st.FaceName = null;
        st.Status = LoadStatus.Idle;   // come prima di caricarsi: i dati letti dal file (Info) restano
        if (name is not null) _ = bridge.UnloadFaceAsync(name);
    }

    /// <summary>
    /// Le famiglie sono state ricostruite (analisi finita, una correzione, cartelle o proposta): gli stili sono oggetti nuovi,
    /// ma i file sono gli stessi. Ogni stile nuovo prende il font già caricato del suo file, senza rileggerlo; gli stili vecchi
    /// rimasti senza erede non li mostra più nessuno e si tolgono subito.
    /// </summary>
    public void Adopt(IEnumerable<FontStyle> fresh)
    {
        if (_faces.Count == 0) return;
        var byFile = new Dictionary<int, FontStyle>();
        foreach (var s in fresh)
            if (s.File is { Id: >= 0 } f) byFile[f.Id] = s;
        foreach (var (id, face) in _faces.ToList())
        {
            var old = face.Node.Value;
            if (old.File is null || !byFile.TryGetValue(old.File.Id, out var now)) { if (!_jobs.ContainsKey(id)) Evict(old); continue; }
            if (ReferenceEquals(now, old) || now.Status == LoadStatus.Ready) continue;
            now.FaceName = old.FaceName;
            now.Status = LoadStatus.Ready;
            now.Info ??= old.Info;
            _faces.Remove(id);
            face.Node.Value = now;
            _faces[now.Id] = face;
        }
    }

    /// <summary>
    /// Leggendo un file si è scoperto che è un variabile con il corsivo dentro (asse slnt/ital): il catalogo deve rifare
    /// le sue tendine (offrono "… Italic") e, con Italic acceso, può mostrarlo inclinato.
    /// </summary>
    public event Action? SlantFound;

    /// <summary>Sono arrivati i dati di un file che prima non li aveva (nome, crediti…): la pagina della famiglia li confronta.</summary>
    public event Action<FontStyle>? InfoRead;
    private int _active, _abandoned;
    private bool _timer;
    private long _order;
    private TaskCompletionSource _idle = Done();

    /// <summary>Quanti font aspettano o si stanno caricando.</summary>
    public int Pending => _jobs.Count;

    /// <summary>
    /// Chiede di caricare uno stile. <paramref name="full"/> vuole anche i testi lunghi dei crediti
    /// (licenza, copyright), che l'analisi della cartella conserva solo accorciati.
    /// </summary>
    public Task EnsureAsync(FontStyle st, int priority = Asked, bool full = false)
    {
        if (st.IsDemo || st.File is null || st.File.Id < 0 || st.Status == LoadStatus.Error) return Task.CompletedTask;
        if (st.Status == LoadStatus.Ready && (!full || st.Info is { Slim: false })) { Touch(st); return Task.CompletedTask; }

        if (_jobs.TryGetValue(st.Id, out var job))
        {
            if (priority > job.Priority) job.Priority = priority;
            if (job.Started && priority > job.RunningAs) job.RunningAs = priority;
            job.Full |= full;
            return job.Done.Task;
        }

        job = new Job(st) { Priority = priority, Order = ++_order, Full = full, Generation = _generation };
        _jobs[st.Id] = job;
        if (st.Status != LoadStatus.Ready) st.Status = LoadStatus.Loading;
        if (_idle.Task.IsCompleted) _idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Schedule();
        return job.Done.Task;
    }

    /// <summary>Lo stile non serve più (è uscito dalla zona vicina allo schermo): se non è ancora partito, lo togliamo dalla coda.</summary>
    public void Drop(FontStyle st)
    {
        if (!_jobs.TryGetValue(st.Id, out var job) || job.Priority >= Asked) return;
        if (job.Started)
        {
            // già partito: non si può fermare la lettura del file, ma il posto va a chi è sullo schermo adesso
            if (job.Abandoned || _abandoned >= MaxAbandoned) return;
            job.Abandoned = true;
            _abandoned++;
            _active--;
            Schedule();
            return;
        }
        _jobs.Remove(st.Id);
        if (st.Status == LoadStatus.Loading) st.Status = LoadStatus.Idle;
        job.Done.TrySetResult();
        CheckIdle();
    }

    /// <summary>Lo stile è uscito dallo schermo ma è ancora vicino: non deve più passare davanti a chi è sullo schermo adesso.</summary>
    public void Lower(FontStyle st)
    {
        if (_jobs.TryGetValue(st.Id, out var job) && !job.Started && job.Priority == OnScreen) job.Priority = Near;
    }

    /// <summary>Si completa quando non c'è nessun font da caricare: l'analisi della cartella lascia passare prima lo schermo.</summary>
    public Task WhenIdleAsync() => _idle.Task;

    private void Pump()
    {
        bool waiting = false;
        while (true)
        {
            var now = DateTime.UtcNow;
            Job? next = null;
            waiting = false;
            foreach (var j in _jobs.Values)
            {
                if (j.Started) continue;
                // le righe che stanno solo passando (barra trascinata, scorrimento veloce) aspettano un attimo
                if (j.Priority < Asked && now - j.Requested < Settle) { waiting = true; continue; }
                if (next is null || j.Priority > next.Priority || (j.Priority == next.Priority && j.Order < next.Order)) next = j;
            }
            if (next is null) break;
            // i font solo vicini allo schermo lasciano liberi gli ultimi posti
            if (next.Priority == Near && _active >= Slots - Reserved) break;
            // tutto occupato: un font sullo schermo prende il posto di uno che è solo vicino
            if (_active >= Slots && !(next.Priority >= OnScreen && YieldNearSlot())) break;
            next.Started = true;
            next.RunningAs = next.Priority;
            _active++;
            _ = RunAsync(next);
        }
        if (waiting) Schedule(Settle / 3);
    }

    /// <summary>Libera il posto dell'ultimo font partito tra quelli solo vicini allo schermo (il file finisce di arrivare per conto suo).</summary>
    private bool YieldNearSlot()
    {
        if (_abandoned >= MaxAbandoned) return false;
        Job? victim = null;
        foreach (var j in _jobs.Values)
            if (j.Started && !j.Abandoned && j.RunningAs == Near && (victim is null || j.Order > victim.Order)) victim = j;
        if (victim is null) return false;
        victim.Abandoned = true;
        _abandoned++;
        _active--;
        return true;
    }

    /// <summary>
    /// Decide chi parte al prossimo fotogramma, non subito: quando molte righe escono insieme dallo schermo
    /// le loro notifiche arrivano una alla volta, e così un posto liberato non va a una riga che sta per uscire anche lei.
    /// </summary>
    private void Schedule(TimeSpan? after = null)
    {
        if (_timer) return;
        _timer = true;
        _ = PumpLaterAsync(after ?? TimeSpan.FromMilliseconds(16));
    }

    private async Task PumpLaterAsync(TimeSpan after)
    {
        await Task.Delay(after);
        _timer = false;
        Pump();
    }

    private async Task RunAsync(Job job)
    {
        var st = job.Style;
        try
        {
            // i byte passano al C# solo se mancano i dati del file (o se servono i testi lunghi dei crediti, o gli assi
            // di un font variabile analizzato prima che l'app li leggesse: servono all'animazione e al corsivo dei variabili)
            bool needInfo = st.Info is null || (job.Full && st.Info.Slim) || (st.Info.IsVariable && FontInfo.NeedsAxes(st.Info) && !st.Info.Error && st.Info.Note is null);
            if (st.Status != LoadStatus.Ready)
            {
                var face = "pf" + st.Id;
                long size = await bridge.LoadFaceAsync(st.File!.Id, face, needInfo);
                if (job.Generation != _generation)
                {
                    // nel frattempo si è aperta un'altra cartella: questo font è arrivato tardi e non lo mostra più nessuno
                    if (size >= 0) _ = bridge.UnloadFaceAsync(face);
                    return;
                }
                st.FaceName = face;
                st.Status = size >= 0 ? LoadStatus.Ready : LoadStatus.Error;
                if (size >= 0) Keep(st, size);
                if (needInfo) Parse(st, await bridge.TakeBytesAsync(st.File.Id));
            }
            else if (needInfo)
            {
                Parse(st, await bridge.ReadBytesAsync(st.File!.Id));
            }
        }
        catch
        {
            st.Status = LoadStatus.Error;
        }
        finally
        {
            if (job.Abandoned) _abandoned--; else _active--;
            _jobs.Remove(st.Id);
            job.Done.TrySetResult();
            Schedule();
            CheckIdle();
        }
    }

    private void Parse(FontStyle st, byte[] bytes)
    {
        if (bytes.Length == 0) return;
        bool had = st.SlantsToItalic, hadInfo = st.Info is not null;
        try { st.Info = OpenTypeReader.Read(bytes); } catch { /* restano i dati che avevamo */ }
        if (!had && st.SlantsToItalic) SlantFound?.Invoke();
        if (!hadInfo && st.Info is not null) InfoRead?.Invoke(st);
    }

    private void CheckIdle()
    {
        if (_jobs.Count == 0) _idle.TrySetResult();
    }

    private static TaskCompletionSource Done()
    {
        var t = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        t.SetResult();
        return t;
    }

    /// <summary>Svuota la coda e toglie dal browser i font caricati, quando si apre un'altra cartella.</summary>
    public void Reset()
    {
        _generation++;
        foreach (var j in _jobs.Values.Where(j => !j.Started).ToList())
        {
            _jobs.Remove(j.Style.Id);
            j.Done.TrySetResult();
        }
        foreach (var st in _recent) { st.FaceName = null; st.Status = LoadStatus.Idle; }
        _recent.Clear();
        _faces.Clear();
        _holds.Clear();
        _bytes = 0;
        _ = bridge.UnloadAllFacesAsync();
        CheckIdle();
    }
}
