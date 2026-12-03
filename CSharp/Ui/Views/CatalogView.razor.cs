using Bfontb.Models;
using Bfontb.Services;
using Bfontb.Ui.Parts;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Bfontb.Ui.Views;

/// <summary>
/// Il catalogo, in due viste: elenco (una riga per famiglia con il testo di prova) o griglia
/// (una scheda «Aa» per famiglia, come in Libro Font, più veloce da scorrere). Entrambe disegnano solo ciò che si vede.
/// Mentre si cerca, ogni famiglia trovata si apre nelle sue varianti (Bodoni, Bodoni Poster, Bodoni Book…):
/// una riga per variante, così si vedono tutte senza entrare nella famiglia.
/// </summary>
public partial class CatalogView : IAsyncDisposable
{
    [Inject] private FontLibrary Lib { get; set; } = default!;
    [Inject] private BrowserBridge Bridge { get; set; } = default!;

    /// <summary>Versione dello stato dell'app (vedi FontLibrary.Version).</summary>
    [Parameter] public int Version { get; set; }

    /// <param name="Title">Il nome da mostrare (la variante, mentre si cerca); null = il nome della famiglia.</param>
    /// <param name="Anchor">La sezione della variante nella pagina della famiglia, dove porta il clic sul nome.</param>
    private sealed record Row(TypeFamily Family, FontStyle Style, string Summary, string CardNote, string? Title = null, string? Anchor = null)
    {
        /// <summary>La variante dello stile mostrato: la tendina dello spessore offre i suoi stili.</summary>
        public string Variant { get; init; } = "";
        public IReadOnlyList<DropdownOption> Options { get; init; } = [];
        /// <summary>Lo stile mostrato è un variabile reso corsivo con il suo asse (slnt/ital).</summary>
        public bool Slanted { get; init; }
        /// <summary>Riga di una sola variante (durante una ricerca): la tendina offre solo i suoi stili.</summary>
        public bool PerVariant { get; init; }
        /// <summary>I variabili tra le scelte di cui non si sa ancora se hanno il corsivo dentro: la riga li fa leggere in sottofondo.</summary>
        public IReadOnlyList<FontStyle> Prefetch { get; init; } = [];
        /// <summary>I formati dei file della riga (OTF, TTF, WOFF2…), e quello di cui la tendina offre gli stili.</summary>
        public IReadOnlyList<string> Formats { get; init; } = [];
        public string Format { get; init; } = "";
        /// <summary>Le scelte della tendina con il loro stile: servono a ritrovare lo stesso stile in un altro formato.</summary>
        public IReadOnlyList<(FontStyle Style, bool Slant, string Value)> Choices { get; init; } = [];
        /// <summary>Il pulsante del nome: apre la famiglia, poi le sue varianti (con quanti stili hanno), per sceglierne una.</summary>
        public IReadOnlyList<DropdownOption> VariantOptions { get; init; } = [];
        /// <summary>La riga mostra una variante variabile: al posto della tendina degli stili, i pesi che il font raggiunge.</summary>
        public bool Variable { get; init; }
        public string Key => Family.Name + "\u0001" + Variant;
    }

    private List<Row> Rows = [];

    /// <summary>Interlinea del testo di prova nel catalogo (un po' d'aria per ascendenti e discendenti).</summary>
    public const string LineHeight = "1.25";

    /// <summary>
    /// Altezza esatta di ogni riga dell'elenco: margini (16 sopra e sotto), intestazione (28), lo spazio sotto di lei (4)
    /// e il filetto (1), cioè 65 px, più due righe di testo (specimens.css, .row).
    /// Deve essere uguale per tutte le righe, altrimenti in Safari lo scorrimento virtuale lascia zone vuote.
    /// </summary>
    private int RowHeight => RowHeightFor(Lib.Size);

    /// <summary>La stessa misura per le righe della pagina di una famiglia, che si comportano come quelle del catalogo.</summary>
    public static int RowHeightFor(int size) => 65 + (int)Math.Ceiling(size * 1.25 * 2);

    /// <summary>Le variabili CSS dell'elenco a righe (altezza della riga, interlinea), per il catalogo e per la pagina di una famiglia.</summary>
    public static string ListStyle(int size) => $"--row-h:{RowHeightFor(size)}px;--spec-lh:{LineHeight}";

    // ---- griglia: sei schede per riga (meno solo se la colonna è stretta), larghe quanto la colonna permette;
    //      il corpo scelto in alto decide quanto è grande «Aa» dentro la scheda. Le righe di schede hanno tutte la stessa altezza ----
    private const int Gap = 16, MaxColumns = 6, MinCard = 180;
    private int Columns => width <= 0 ? MaxColumns : Math.Clamp((width + Gap) / (MinCard + Gap), 1, MaxColumns);
    private int CardWidth => width <= 0 ? 300 : (width - (Columns - 1) * Gap) / Columns;
    private int TileHeight => Golden.Height(CardWidth);                       // rettangolo aureo: larga φ volte l'altezza
    private int GridRowHeight => TileHeight + 64;                             // riquadro + nome su due righe + spazio
    private double AaSize => Math.Round(CardWidth * AaShareFor(Lib.Size), 1);

    /// <summary>
    /// «Aa» in proporzione alla scheda, secondo il corpo scelto in alto: da 1/φ³ (circa un quarto) della larghezza ai corpi
    /// piccoli fino a 1/φ² (poco più di un terzo) ai grandi, così sta nel riquadro aureo. Serve anche alla pagina di una famiglia.
    /// </summary>
    public static double AaShareFor(int size) => Math.Clamp(0.18 + size / 400.0, Golden.Minor3, Golden.Minor2);

    private List<Row[]> GridRows = [];
    private int gridColumns;

    private ElementReference wrapEl;

    /// <summary>Per l'alfabeto a sinistra: dove inizia ogni lettera nel catalogo, come «A:0,B:12,…»
    /// (indice della riga, o della fila di schede nella griglia). Un clic su una lettera fa saltare lì anche il catalogo (bfontb.js),
    /// che è a scorrimento virtuale: le righe lontane non ci sono ancora, ma sono tutte alte uguali.</summary>
    private string AzMap
    {
        get
        {
            var sb = new System.Text.StringBuilder();
            var seen = new HashSet<string>();
            for (int i = 0; i < Rows.Count; i++)
            {
                var l = FontLibrary.LetterOf(Rows[i].Family.Name);
                if (seen.Add(l)) sb.Append(sb.Length > 0 ? "," : "").Append(l).Append(':').Append(Lib.GridView ? i / Math.Max(1, gridColumns) : i);
            }
            return sb.ToString();
        }
    }
    private int AzItemHeight => Lib.GridView ? GridRowHeight : RowHeight;
    private DotNetObjectReference<CatalogView>? selfRef;
    private int width;
    private bool watching;

    protected override void OnParametersSet()
    {
        var filters = Lib.Filters;
        var label = string.Join(" ", FontClassifier.All.Where(a => filters.HasFlag(a.Trait)).Select(a => a.Label));
        var q = Lib.Query.Trim();
        if (q.Length > 0) { Rows = Lib.VisibleFamilies().SelectMany(f => VariantRows(f, q, filters, label)).Select(WithPick).ToList(); BuildGrid(); return; }
        Rows = Lib.VisibleFamilies()
            .Select(f => (f, rep: f.Representative(filters)))
            .Where(x => x.rep is not null)
            .Select(x =>
            {
                int n = x.f.Count(false);
                int v = x.f.VariantNames(false).Count();
                string summary, note = $"{n} {Fmt.Plural(n, "style", "styles")}";
                if (filters != FontTrait.None)
                {
                    int m = x.f.Matching(filters).Count();
                    summary = m > 0 && m < n ? $"{m} {label} {Fmt.Plural(m, "style", "styles")} of {n}" : note;
                    if (m > 0 && m < n) note = $"{m} of {n} styles";
                }
                else summary = note;
                // prima le varianti, poi gli stili (come nel percorso della famiglia: variant · style · glyph)
                if (v > 1) summary = $"{v} variants · " + summary;
                var variant = x.f.Variants.First(kv => kv.Value.Contains(x.rep!)).Key;
                // con il filtro Variable la riga mostra una variante variabile per volta (si sceglie con il pulsante del nome,
                // che offre solo quelle): si sceglie il peso, come per ogni variante variabile
                var allowed = filters.HasFlag(FontTrait.Variable)
                    ? x.f.VariantNames(false).Where(n => x.f.Variants[n].Any(s => (s.Traits(x.f.Name, n) & filters) == filters)).ToList()
                    : null;
                // senza una scelta, tra le variabili quella con meno fronzoli ("ABC Arizona Sans Variable", non "Mix Variable")
                if (allowed is { Count: > 0 } && !allowed.Contains(variant)) variant = allowed.OrderBy(x.f.VariantScore).First();
                else if (allowed is { Count: > 1 }) variant = allowed.OrderBy(x.f.VariantScore).ThenBy(n => n.Length).First();
                // la variante scelta nel pulsante del nome, se c'è ancora (con Italic: se ha corsivi)
                if (Lib.CatalogVariants.TryGetValue(x.f.Name, out var chosen) && x.f.Variants.ContainsKey(chosen) && chosen != "Web"
                    && (allowed is null || allowed.Contains(chosen))
                    && (!Lib.Italic || x.f.Variants[chosen].Any(s => s.HasItalic)))
                    variant = chosen;
                // in corsivo: se la variante del regular non ha corsivi, la riga mostra la prima variante che li ha
                if (Lib.Italic && !x.f.Variants[variant].Any(s => s.HasItalic))
                    variant = x.f.VariantNames(false).FirstOrDefault(n => x.f.Variants[n].Any(s => s.HasItalic)) ?? variant;
                var rep = variant == x.f.Variants.First(kv => kv.Value.Contains(x.rep!)).Key ? x.rep! : x.f.Variants[variant][0];
                return WithPick(new Row(x.f, rep, summary, note) { Variant = variant, VariantOptions = VariantChoices(x.f, allowed) });
            })
            .ToList();
        BuildGrid();
    }

    /// <summary>
    /// Le righe di una famiglia trovata con la ricerca: una per variante. Se la ricerca trova il nome della famiglia
    /// ci sono tutte le varianti, altrimenti solo quelle che la contengono (es. "condensed"); con i filtri,
    /// solo le varianti che hanno almeno uno stile che risponde.
    /// </summary>
    private IEnumerable<Row> VariantRows(TypeFamily f, string q, FontTrait filters, string label)
    {
        bool wholeFamily = f.Name.Contains(q, StringComparison.OrdinalIgnoreCase);
        var names = f.VariantNames(false).Where(v => wholeFamily || v.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var v in names)
        {
            var all = f.Variants[v];
            if (Lib.Italic && !all.Any(s => s.HasItalic)) continue;   // in corsivo: le varianti senza corsivo non ci sono
            var matching = filters == FontTrait.None ? all : all.Where(s => (s.Traits(f.Name, v) & filters) == filters).ToList();
            if (matching.Count == 0) continue;
            var rep = matching.OrderBy(s => s.Italic).ThenBy(s => Math.Abs(s.Weight - 400)).ThenBy(s => s.FileName.Length).First();
            int n = all.Count, m = matching.Count;
            string note = $"{n} {Fmt.Plural(n, "style", "styles")}", summary = note;
            if (m < n) { summary = $"{m} {label} {Fmt.Plural(m, "style", "styles")} of {n}"; note = $"{m} of {n} styles"; }
            // il nome della variante di solito comprende quello della famiglia ("Bodoni Poster"); se no, lo si aggiunge
            string title = v == f.Name || v.StartsWith(f.Name, StringComparison.OrdinalIgnoreCase) ? v : $"{f.Name} {v}";
            yield return new Row(f, rep, summary, note, title, v == f.Name ? null : FontLibrary.VariantAnchor(v)) { Variant = v, PerVariant = true };
        }
    }

    /// <summary>
    /// La tendina dello spessore della riga (gli stili della sua variante, dal più leggero; con Italic, solo i corsivi) e lo stile mostrato:
    /// quello scelto con la tendina della riga, se c'è; altrimenti il più vicino allo spessore scelto in alto
    /// (Weight, di solito Regular) e dritto o corsivo come chiesto in alto (Italic), tra gli stili che rispondono ai filtri.
    /// </summary>
    private Row WithPick(Row r)
    {
        static List<FontStyle> Order(IEnumerable<FontStyle> l) => l.OrderBy(s => s.Weight).ThenBy(s => s.Italic).ThenBy(s => Path.GetFileNameWithoutExtension(s.FileName), StringComparer.Ordinal).ToList();
        // con un filtro acceso la tendina della famiglia raccoglie gli stili che rispondono da tutte le sue varianti
        // (es. con Variable: Flare Variable, Mix Variable, Sans Variable…), prima quelli della variante della riga;
        // senza filtri, o nella riga di una sola variante (ricerca), solo gli stili della variante
        var filters = Lib.Filters;
        // (non con Variable: lì la riga è una variante variabile, scelta con il pulsante del nome)
        bool across = filters != FontTrait.None && !r.PerVariant && !filters.HasFlag(FontTrait.Variable);
        var variants = across
            ? r.Family.VariantNames(false).OrderBy(v => v == r.Variant ? 0 : 1).ToList()
            : [r.Variant];
        var groups = variants
            .Select(v => (Variant: v, Styles: Order(r.Family.Variants[v].Where(s => !(across || filters.HasFlag(FontTrait.Variable)) || (s.Traits(r.Family.Name, v) & filters) == filters))))
            .Where(g => g.Styles.Count > 0)
            .ToList();
        if (groups.Count == 0) groups = [(r.Variant, Order(r.Family.Variants[r.Variant]))];
        // con Italic acceso la tendina (e le maniglie della griglia) offrono solo i corsivi, compresi i variabili che lo hanno dentro
        if (Lib.Italic && groups.Any(g => g.Styles.Any(s => s.HasItalic)))
            groups = groups.Select(g => (g.Variant, g.Styles.Where(s => s.HasItalic).ToList())).Where(g => g.Item2.Count > 0).ToList();

        // una variante variabile (senza filtri che mescolino le varianti): si sceglie il peso, non lo stile, e il formato
        // è quello del file variabile (TTF), senza i file per il web
        bool variable = !across && IsVariable(r.Variant, groups.FirstOrDefault(g => g.Variant == r.Variant).Styles ?? r.Family.Variants[r.Variant]);
        // i file per il web della famiglia (la variante Web): un formato in più tra cui scegliere, accanto a OTF e TTF
        var web = new List<FontStyle>();
        if (!variable && !r.PerVariant && r.Variant != "Web" && r.Family.Variants.TryGetValue("Web", out var webList))
        {
            web = Order(webList.Where(s => filters == FontTrait.None || (s.Traits(r.Family.Name, "Web") & filters) == filters));
            if (Lib.Italic && web.Any(s => s.HasItalic)) web = web.Where(s => s.HasItalic).ToList();
        }
        // il formato: quello scelto per la riga, se c'è ancora; se no il più frequente tra i file della variante (a pari: OTF, TTF…),
        // e quelli per il web solo se la variante non ha altro
        var formats = groups.SelectMany(g => g.Styles).Concat(web).Select(s => s.Format).Distinct().OrderBy(FormatRank).ThenBy(f => f, StringComparer.Ordinal).ToList();
        var ownAll = (groups.FirstOrDefault(g => g.Variant == r.Variant).Styles ?? groups[0].Styles);
        var format = Lib.CatalogFormats.TryGetValue(r.Key, out var chosen) && formats.Contains(chosen)
            ? chosen
            : (ownAll.Count > 0 ? ownAll : web).GroupBy(s => s.Format).OrderByDescending(g => g.Count()).ThenBy(g => FormatRank(g.Key)).Select(g => g.Key).FirstOrDefault() ?? "";
        if (formats.Count > 1)
        {
            var kept = groups.Select(g => (g.Variant, g.Styles.Where(s => s.Format == format).ToList())).Where(g => g.Item2.Count > 0).ToList();
            var webKept = web.Where(s => s.Format == format).ToList();
            if (webKept.Count > 0) kept.Add(("Web", webKept));
            if (kept.Count > 0) groups = kept;
        }

        // le scelte: ogni stile col suo nome (davanti il nome della variante, se non è quella della riga);
        // un variabile con il corsivo dentro offre anche "… Italic" (solo quello, con Italic acceso)
        var options = new List<(FontStyle Style, bool Slant, DropdownOption Option)>();
        foreach (var (variant, styles) in groups)
        {
            var names = StyleLabels.Distinct(styles);
            foreach (var s in styles)
            {
                // il formato non si ripete accanto a ogni stile: è scritto (e si sceglie) nel pulsante accanto alla tendina
                var name = WithVariant(r.Family.Name, across && variant != "Web" ? variant : null, names[s].Text);
                var note = names[s].Format;   // solo se nello stesso formato due file hanno lo stesso nome (es. OTF e OTF CFF2: mai, ma per sicurezza)
                if (!s.SlantsToItalic) { options.Add((s, false, new DropdownOption(s.Path, name, note))); continue; }
                if (!Lib.Italic) options.Add((s, false, new DropdownOption(s.Path, name, note)));
                options.Add((s, true, new DropdownOption(s.Path + FontStyle.ItalicMark, name + " Italic", note)));
            }
        }
        var own = groups.FirstOrDefault(g => g.Variant == r.Variant).Styles ?? groups[0].Styles;
        var shown = Lib.CatalogPicks.TryGetValue(r.Key, out var value) && options.FirstOrDefault(o => o.Option.Value == value) is { Style: not null } picked
            ? (picked.Style, picked.Slant)
            : Nearest(r, own) is { } near ? (near, Lib.Italic && near.SlantsToItalic) : (r.Style, false);
        var prefetch = groups.SelectMany(g => g.Styles)
            .Where(s => s.Status != LoadStatus.Ready && (s.Info is null || (s.Info.IsVariable && FontInfo.NeedsAxes(s.Info)))
                        && (s.Info?.IsVariable ?? s.FileName.Contains("Variable", StringComparison.OrdinalIgnoreCase) || s.FileName.Contains("VF")))
            .ToList();
        return r with
        {
            Style = shown.Item1, Slanted = shown.Item2, Options = options.Select(o => o.Option).ToList(), Prefetch = prefetch,
            Formats = formats, Format = format, Choices = options.Select(o => (o.Style, o.Slant, o.Option.Value)).ToList(),
            Variable = variable,
        };
    }

    /// <summary>Una variante fatta solo di font variabili: dal nome ("ABC Simon Mono Variable") o dai file (fvar, "VF", "Variable").</summary>
    private static bool IsVariable(string variant, IReadOnlyList<FontStyle> styles) =>
        System.Text.RegularExpressions.Regex.IsMatch(variant, @"\bVariable\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
        || (styles.Count > 0 && styles.All(s => s.Info?.IsVariable
            ?? (s.FileName.Contains("Variable", StringComparison.OrdinalIgnoreCase) || System.Text.RegularExpressions.Regex.IsMatch(s.FileName, @"(?<![a-z])VF(?![a-z])"))));

    // l'ordine dei formati nel pulsante: prima quelli da scrivania, poi quelli per il web
    private static int FormatRank(string f) => f switch { "OTF" => 0, "TTF" => 1, "TTC" => 2, "OTC" => 3, "WOFF2" => 4, "WOFF" => 5, _ => 6 };

    /// <summary>
    /// Un altro formato per la riga: la tendina offre i suoi stili, e si mostra lo stesso stile (Book OTF → Book TTF);
    /// se in quel formato non c'è, quello più vicino allo spessore scelto in alto.
    /// </summary>
    private void PickFormat(Row r, string format)
    {
        Lib.CatalogFormats[r.Key] = format;
        Lib.CatalogPicks.Remove(r.Key);
        var next = WithPick(r);
        var same = next.Choices.FirstOrDefault(c => c.Slant == r.Slanted && c.Style.Label == r.Style.Label && c.Style.Italic == r.Style.Italic);
        if (same.Style is null) same = next.Choices.FirstOrDefault(c => c.Slant == r.Slanted && c.Style.Weight == r.Style.Weight && c.Style.Italic == r.Style.Italic);
        if (same.Style is not null) Lib.CatalogPicks[r.Key] = same.Value;
        OnParametersSet();
    }

    /// <summary>
    /// Il nome di uno stile di un'altra variante: la parte che distingue la variante ("ABC Arizona Flare Variable" → "Flare Variable")
    /// seguita dalle parole dello stile che non dice già ("Variable" → niente, "Bold" → "Flare Bold").
    /// </summary>
    private static string WithVariant(string family, string? variant, string label)
    {
        if (variant is null) return label;
        var part = variant.StartsWith(family, StringComparison.OrdinalIgnoreCase) ? variant[family.Length..].Trim() : variant;
        if (part.Length == 0) return label;
        var have = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var rest = label.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !have.Contains(w, StringComparer.OrdinalIgnoreCase));
        return string.Join(" ", have.Concat(rest));
    }

    private FontStyle? Nearest(Row r, List<FontStyle> styles)
    {
        var filters = Lib.Filters;
        var pool = filters == FontTrait.None ? styles : styles.Where(s => (s.Traits(r.Family.Name, VariantOf(r.Family, s)) & filters) == filters).ToList();
        if (pool.Count == 0) pool = styles;
        int w = Lib.Weight;
        bool italic = Lib.Italic;   // il corsivo (o il dritto) se la variante ce l'ha, poi lo spessore più vicino
        return pool.OrderBy(s => (italic ? s.HasItalic : s.Italic) != italic).ThenBy(s => Math.Abs(s.Weight - w)).ThenBy(s => s.Weight).ThenBy(s => s.FileName.Length).FirstOrDefault();
    }

    private static string VariantOf(TypeFamily f, FontStyle s) => f.Variants.FirstOrDefault(kv => kv.Value.Contains(s)).Key ?? f.Name;

    /// <summary>Scelta dalla tendina di una riga: resta finché non si apre un'altra cartella (anche uscendo dal catalogo).</summary>
    /// <summary>Le voci della freccia accanto al nome: con più di una variante, le varianti (quella senza fronzoli per prima).</summary>
    private List<DropdownOption> VariantChoices(TypeFamily f, IReadOnlyCollection<string>? only = null)
    {
        var main = f.MainVariant();
        var names = f.VariantNames(false).Where(v => only is null || only.Contains(v))
            .OrderBy(v => v == main ? 0 : 1).ThenBy(v => only is null ? 0 : f.VariantScore(v)).ToList();
        if (names.Count < 2) return [];
        return names.Select(v => new DropdownOption(v, v, $"{f.Variants[v].Count} {Fmt.Plural(f.Variants[v].Count, "style", "styles")}")).ToList();
    }

    // una voce della freccia accanto al nome: la riga mostra quella variante (il nome, invece, apre la famiglia)
    private void PickVariant(Row r, string v)
    {
        Lib.CatalogVariants[r.Family.Name] = v;
        OnParametersSet();
    }

    private void PickStyle(Row r, string path)
    {
        Lib.CatalogPicks[r.Key] = path;
        OnParametersSet();
    }

    private void BuildGrid()
    {
        gridColumns = Columns;
        GridRows = Rows.Chunk(gridColumns).ToList();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (watching || disposed) return;
        watching = true;
        selfRef = DotNetObjectReference.Create(this);
        // il catalogo può chiudersi mentre aspetta il JavaScript (l'app si apre su un'altra pagina, es. /app/settings)
        try { await Bridge.WatchWidthAsync(wrapEl, selfRef); }
        catch (ObjectDisposedException) { }
        catch (JSException) { }
    }

    private bool disposed;

    /// <summary>La colonna ha cambiato larghezza (finestra ridimensionata): ricalcoliamo le schede per riga e la loro misura.</summary>
    [JSInvokable]
    public void OnWidth(int w)
    {
        if (w == width) return;
        width = w;
        if (Columns != gridColumns) BuildGrid();
        StateHasChanged();   // anche con le stesse colonne: le schede si allargano o si stringono con la colonna
    }

    private string GridStyle =>
        $"--cols:{gridColumns};--gap:{Gap}px;--tile-h:{TileHeight}px;--grow-h:{GridRowHeight}px";

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        try { await Bridge.UnwatchWidthAsync(wrapEl); } catch (JSException) { }
        selfRef?.Dispose();
    }
}
