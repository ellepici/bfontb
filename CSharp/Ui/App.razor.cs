using Bfontb.Models;
using Bfontb.Services;
using Bfontb.Ui.Parts;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Bfontb.Ui;

public partial class App : IDisposable
{
    [Inject] private FontLibrary Lib { get; set; } = default!;
    [Inject] private BrowserBridge Bridge { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;
    /// <summary>Chiaro/scuro dei componenti Blazor Blueprint (il pulsante BbDarkModeToggle lo cambia attraverso questo servizio).</summary>
    [Inject] private BlazorBlueprint.Components.ThemeService BbTheme { get; set; } = default!;

    private ElementReference pickInput;
    private DotNetObjectReference<FontLibrary>? libRef;
    private CancellationTokenSource? queryDelay;

    /// <summary>Righe dell'indice a sinistra: la lettera compare solo sulla prima famiglia che la usa.</summary>
    private sealed record IndexRow(string? Letter, TypeFamily Family);
    private List<IndexRow> IndexRows = [];

    // l'alfabeto accanto all'elenco: A–Z e "#" (nomi che iniziano con una cifra o un segno); Letters: quelle con almeno una famiglia
    private static readonly string[] Alphabet = [.. Enumerable.Range('A', 26).Select(c => ((char)c).ToString()), "#"];
    private HashSet<string> Letters = [];

    // il clic su una lettera lo gestisce bfontb.js (azHand): fa saltare l'elenco e il catalogo e accende la lettera

    /// <summary>Un filtro per caratteristica, con il numero di famiglie che la hanno tra quelle cercate.</summary>
    private sealed record TraitChip(FontTrait Trait, string Label, int Count, bool Active);
    private List<TraitChip> TraitChips = [];
    private int WebCount;   // famiglie con font web (con ricerca e filtri attivi): il numero accanto a "Web"

    /// <summary>Il testo nel campo: vuoto quando si prova il pangram (lo si vede in grigio, come suggerimento), se no quello scritto.</summary>
    private string SampleBoxValue => Lib.SampleText is var t && (t == FontLibrary.Presets["Pangram"] || t == FontLibrary.NameToken) ? "" : Lib.SampleText;

    protected override async Task OnInitializedAsync()
    {
        Lib.Changed += OnLibraryChanged;
        // l'indirizzo con cui si è aperta l'app (/app/family/…): solo da leggere, le viste le cambia l'app
        await Lib.InitAsync("/" + Nav.ToBaseRelativePath(Nav.Uri));
        BuildIndex();
        // il pulsante chiaro/scuro parte dall'aspetto dell'app (quello scelto o, in automatico, quello del sistema);
        // quando lo si preme, l'app prende la scelta e la ricorda (pf.theme)
        await BbTheme.InitializeAsync();
        await BbTheme.SetDarkModeAsync(Lib.ShownTheme == "dark");
        BbTheme.OnThemeChanged += OnBbThemeChanged;
    }

    private void OnBbThemeChanged() => _ = InvokeAsync(async () =>
    {
        var theme = BbTheme.IsDarkMode ? "dark" : "light";
        if (theme != Lib.ShownTheme) await Lib.SetThemeAsync(theme);
    });

    /// <summary>
    /// Cosa mostra la colonna dei caratteri: quando cambia, la si riporta in cima; tornando al catalogo (con gli stessi
    /// filtri, ricerca e griglia/elenco) si riparte invece da dove lo si era lasciato. Vedi showView in bfontb.js.
    /// </summary>
    private string? shownKey;
    private string ShownKey => Lib.View switch
    {
        View.Family => $"{Lib.View}|{Lib.CurrentFamily}|{Lib.Filters}",
        View.Style => $"{Lib.View}|{Lib.CurrentStylePath}",
        _ => $"{Lib.View}|{Lib.Query}|{Lib.Filters}|{Lib.GridView}",
    };

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        var key = ShownKey;
        if (firstRender)
        {
            shownKey = key;
            libRef = DotNetObjectReference.Create(Lib);
            await Bridge.InitAsync(libRef, pickInput);
            await SyncUrlAsync();
            return;
        }
        if (key != shownKey)
        {
            shownKey = key;
            await Bridge.ShowViewAsync(key, restore: Lib.View == View.Catalog);
        }
        await RevealFamilyAsync();
        await SyncUrlAsync();
    }

    /// <summary>
    /// Aggiorna l'indirizzo e il titolo della scheda quando cambia la vista: un passo nuovo nella cronologia, così
    /// Indietro e Avanti del browser funzionano (filtri, ricerca e dimensioni non cambiano l'indirizzo).
    /// </summary>
    /// <summary>
    /// Aperta una famiglia (dall'indice a sinistra, dal catalogo, dal percorso, con Indietro…): l'indice scorre finché
    /// la famiglia è in cima, così sotto si vedono le sue varianti.
    /// </summary>
    private string? revealedFamily;
    private async Task RevealFamilyAsync()
    {
        var current = Lib.View is View.Family or View.Style && !Lib.IsDemo ? Lib.CurrentFamily : null;
        if (current == revealedFamily) return;
        revealedFamily = current;
        if (current is not null) await Bridge.RevealFamilyAsync();
    }

    private string? shownTitle;
    private async Task SyncUrlAsync()
    {
        var url = Lib.UrlFor();
        var title = Lib.TitleFor();
        if (url == Lib.ShownUrl && !Lib.ReplaceUrl)
        {
            if (title != shownTitle) { shownTitle = title; await Bridge.SetTitleAsync(title); }
            return;
        }
        var replace = Lib.ReplaceUrl;
        Lib.ReplaceUrl = false;
        Lib.ShownUrl = url;
        shownTitle = title;
        await Bridge.GoUrlAsync(url, title, replace);
    }

    private void OnLibraryChanged()
    {
        BuildIndex();
        InvokeAsync(StateHasChanged);
    }

    private void BuildIndex()
    {
        var rows = new List<IndexRow>();
        string last = "";
        foreach (var f in Lib.VisibleFamilies())
        {
            var letter = FontLibrary.LetterOf(f.Name);
            rows.Add(new IndexRow(letter != last ? letter : null, f));
            last = letter;
        }
        IndexRows = rows;
        Letters = rows.Where(r => r.Letter is not null).Select(r => r.Letter!).ToHashSet();

        // conteggi calcolati sulle famiglie che rispondono anche agli altri filtri attivi, compreso Italic (solo quelle con corsivi)
        var searched = Lib.SearchedFamilies().Where(Lib.MatchesItalic).Select(f => f.Traits()).ToList();
        TraitChips = FontClassifier.All.Where(a => a.Trait != FontTrait.Symbol).Select(a =>   // "Symbols" non è fra i filtri
        {
            var need = Lib.Filters | a.Trait;
            int count = searched.Count(t => (t & need) == need);
            return new TraitChip(a.Trait, a.Label, count, Lib.Filters.HasFlag(a.Trait));
        }).ToList();
        WebCount = Lib.WebFamilyCount();
    }

    /// <summary>Link social in alto a destra, accanto a Settings (loghi Phosphor, la tazza Material). Indirizzi da sostituire con i profili veri.</summary>
    private static readonly (string Name, string Icon, string Url)[] Social =
    [
        ("Buy me a coffee", "coffee", "https://buymeacoffee.com/ellepici"),   // per primo: chi vuole sostenere l'app
        ("Instagram", "instagram-logo", "https://www.instagram.com/"),
        ("Threads", "threads-logo", "https://www.threads.com/"),
        ("X", "x-logo", "https://x.com/"),
        ("GitHub", "github-logo", "https://github.com/ellepici/bfontb"),   // il codice dell'app (open source, AGPL)
    ];
    /// <summary>Una super famiglia: ha almeno due varianti, come per la tendina accanto al nome nel catalogo. Le varianti web non contano.</summary>
    private static bool HasVariants(TypeFamily f) => f.VariantNames(false).Skip(1).Any();

    // Varianti aperte sotto il nome nella colonna di sinistra: la famiglia aperta le mostra da sé (finché non si chiudono
    // con la freccia), le altre solo se aperte con la freccia.
    private readonly HashSet<string> expanded = [];
    private string? collapsedOpen;   // la famiglia aperta di cui si sono chiuse le varianti

    private bool IsOpenFamily(TypeFamily f) => Lib.View is View.Family or View.Style && Lib.CurrentFamily == f.Name;
    private bool IsExpanded(TypeFamily f) => IsOpenFamily(f) ? collapsedOpen != f.Name : expanded.Contains(f.Name);

    private void ToggleVariants(TypeFamily f)
    {
        if (IsOpenFamily(f)) collapsedOpen = collapsedOpen == f.Name ? null : f.Name;
        else if (!expanded.Remove(f.Name)) expanded.Add(f.Name);
    }

    /// <summary>Le varianti da mostrare sotto la famiglia (nessuna se ne ha una sola con il suo stesso nome).</summary>
    private List<(string Name, int Count)> VariantList(TypeFamily f)
    {
        // con un filtro o con Italic: solo le varianti che hanno stili che rispondono, con il loro numero
        var list = f.VariantNames(false).Select(v => (v, Lib.ShownStyles(f, v).Count())).Where(x => x.Item2 > 0).ToList();
        if (list.Count == 0 || (list.Count == 1 && list[0].v == f.Name)) return [];
        return list;
    }

    private string IsCurrentVariant(TypeFamily f, string variant) =>
        Lib.View == View.Style && Lib.CurrentStyle is { } r && r.Family == f && r.Variant == variant ? "true" : "false";

    /// <summary>
    /// Nella pagina di uno stile si passa alla variante tenendo lo stesso stile (Book, Bold…);
    /// dalla pagina della famiglia si apre la pagina dei glifi della variante, partendo dal suo stile più sottile.
    /// </summary>
    private void OpenVariant(TypeFamily f, string variant)
    {
        if (Lib.View == View.Style) { Lib.OpenVariant(f, variant, Lib.CurrentStyle?.Style); return; }
        if (!f.Variants.TryGetValue(variant, out var list) || list.Count == 0) return;
        var lightest = list.OrderBy(s => s.Weight).ThenBy(s => s.Italic).ThenBy(s => Path.GetFileNameWithoutExtension(s.FileName), StringComparer.Ordinal).First();
        Lib.OpenStyle(lightest, f.Name);
    }

    /// <summary>
    /// Clic su una famiglia della colonna di sinistra: la apre; se è già aperta (nella sua pagina), un secondo clic
    /// la richiude e si torna al catalogo, come togliendo la selezione.
    /// </summary>
    private void PickFamily(TypeFamily f)
    {
        if (collapsedOpen == f.Name) collapsedOpen = null;   // riaperta: di nuovo con le sue varianti
        if (Lib.View == View.Family && Lib.CurrentFamily == f.Name) Lib.ShowCatalog();
        else Lib.OpenFamily(f.Name);
    }

    private string IsCurrent(TypeFamily f) => Lib.View is View.Family or View.Style && Lib.CurrentFamily == f.Name ? "true" : "false";
    // ---- menu in alto a destra (BbDropdownMenu: si apre e si chiude da sé): impostazioni, pagine e social ----
    private bool IsFeedback(FeedbackKind kind) => Lib.View == View.Feedback && Lib.Feedback == kind;

    /// <summary>
    /// Una nostra icona (Material Symbols o Phosphor, vedi Icons.cs) da passare allo spazio "Icon" dei componenti Blazor Blueprint:
    /// lì un tag &lt;Icon&gt; indicherebbe lo spazio stesso, non il nostro componente.
    /// </summary>
    private static RenderFragment Ico(string name) => Icon.Of(name);

    /// <summary>Impostazioni dal menu: le apre e, se sono già aperte, le chiude (si torna dove si era).</summary>
    private void MenuSettings()
    {
        if (Lib.View == View.Settings) Lib.CloseSettings();
        else Lib.OpenSettings();
    }

    // il campo svuotato torna al pangram; il pulsante a sinistra ci torna subito
    private Task OnSampleChanged(string? text) => Lib.SetSampleAsync(string.IsNullOrEmpty(text) ? FontLibrary.Presets["Pangram"] : text);
    private Task ResetSample() => Lib.SetSampleAsync(FontLibrary.Presets["Pangram"]);

    // valori scritti a mano: "48", "48 pt", "10,5" (arrotondato); tracking "−50", "-50", "+25"
    private const int MinSize = 4, MaxSize = 400, MinTracking = -500, MaxTracking = 1000;

    private static string? ParseSize(string s) =>
        ParseNumber(s.Replace("pt", "", StringComparison.OrdinalIgnoreCase)) is double d ? Math.Clamp((int)Math.Round(d), MinSize, MaxSize).ToString() : null;

    private static string? ParseTracking(string s) =>
        ParseNumber(s) is double d ? Math.Clamp((int)Math.Round(d), MinTracking, MaxTracking).ToString() : null;

    private static double? ParseNumber(string s)
    {
        s = s.Trim().Replace('\u2212', '-').Replace(',', '.').Replace(" ", "").TrimStart('+');
        return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;
    }

    /// <summary>I colori scelti per i testi di prova, per il CSS (vedi .app.tinted in specimens.css e style-page.css).</summary>
    // "tinted": c'è un colore scelto in Colors; "papered": c'è anche lo sfondo (solo allora i campioni hanno un riquadro colorato)
    // "no-kern": crenatura spenta; "hyphenate": sillabazione accesa (vedi tokens.css)
    private string AppClass => (Lib.InkColor is null && Lib.PaperColor is null ? "app" : Lib.PaperColor is null ? "app tinted" : "app tinted papered") + (Lib.Kerning ? "" : " no-kern") + (Lib.Hyphenate ? " hyphenate" : "");

    private string? ColorVars =>
        (Lib.InkColor is { } ink ? $"--spec-ink:{ink};" : "") + (Lib.PaperColor is { } paper ? $"--spec-paper:{paper};" : "") is { Length: > 0 } v ? v : null;

    private Task OnSize(string v) => int.TryParse(v, out var s) ? Lib.SetSizeAsync(s) : Task.CompletedTask;

    /// <summary>Lo spessore in uso, per il pulsante della tendina (Regular, Bold…).</summary>
    private string WeightLabel => FontLibrary.Weights.FirstOrDefault(w => w.Value == Lib.Weight).Name ?? Lib.Weight.ToString();

    // corpo e spaziatura scritti a mano (al tasto Invio o lasciando il campo): un valore che non si legge rimette quello di prima,
    // ridisegnando il campo (numKey cambia)
    private int numKey;
    private async Task OnSizeText(string? text)
    {
        if (ParseSize(text ?? "") is string v) await OnSize(v);
        numKey++;
    }
    private void OnTrackText(string? text)
    {
        if (ParseTracking(text ?? "") is string v) OnTrack(v);
        numKey++;
    }

    /// <summary>
    /// Nella pagina di uno stile spessore, corsivo e corpo non cambiano nulla: lo stile è quello scelto,
    /// e caratteri e scala dei corpi hanno misure loro. I comandi restano visibili ma spenti.
    /// </summary>
    private bool StyleOff => Lib.View == View.Style;

    /// <summary>La spaziatura conta solo nella prova dello stile, non nella tabella dei caratteri.</summary>
    private bool TrackOff => StyleOff && Lib.StyleGlyphsTab;

    /// <summary>
    /// Spessore e corsivo scelgono quale stile di ogni famiglia mostra il catalogo: fuori dal catalogo (pagina della famiglia,
    /// che mostra già tutti gli stili, pagina di uno stile, impostazioni, crediti, segnalazioni) non cambiano nulla e si spengono.
    /// </summary>
    private bool CatalogOnlyOff => Lib.View != View.Catalog;

    /// <summary>Filtro Variable acceso (lo spessore dei variabili si anima da solo) o fuori dal catalogo: la tendina dello spessore si spegne.</summary>
    // prima di aprire una cartella (demo) spessore e corsivo si vedono ma sono spenti: non ci sono ancora font da cambiare
    private bool WeightOff => Lib.Filters.HasFlag(FontTrait.Variable) || CatalogOnlyOff || Lib.IsDemo;

    private bool ItalicOff => CatalogOnlyOff || Lib.IsDemo;

    // il suggerimento dice perché il comando è spento
    private string OffWhere => Lib.View switch
    {
        View.Style => "not used on the style page",
        View.Family => "the family page already shows every style",
        _ => "used only in the catalog",
    };

    private string ItalicTitle => Lib.IsDemo ? "Italic: open a folder first" : CatalogOnlyOff ? $"Italic: {OffWhere}" : "Italic: the catalog in italics, only the families that have them";

    private string WeightTitle => Lib.IsDemo ? "Weight: open a folder first" : CatalogOnlyOff ? $"Weight: {OffWhere}" : WeightOff ? "Weight: variable fonts animate it on their own" : "Weight";

    private Task OnWeight(string v) => int.TryParse(v, out var w) ? Lib.SetWeightAsync(w) : Task.CompletedTask;

    /// <summary>−50, 0, +25: il segno dice subito se le lettere si stringono o si allargano.</summary>
    private static string TrackLabel(int t) => t switch { < 0 => $"\u2212{-t}", > 0 => $"+{t}", _ => "0" };

    private void OnTrack(string v)
    {
        if (int.TryParse(v, out var t)) _ = Lib.SetTrackingAsync(t);
    }

    private Task ToggleWeb() => Lib.SetWebOnlyAsync(!Lib.WebOnly);

    private async Task OnQueryInput(ChangeEventArgs e)
    {
        queryDelay?.Cancel();
        queryDelay = new CancellationTokenSource();
        var token = queryDelay.Token;
        try { await Task.Delay(150, token); } catch (TaskCanceledException) { return; }
        await Lib.SetQueryAsync(e.Value?.ToString() ?? "");
    }

    public void Dispose()
    {
        Lib.Changed -= OnLibraryChanged;
        BbTheme.OnThemeChanged -= OnBbThemeChanged;
        libRef?.Dispose();
    }
}
