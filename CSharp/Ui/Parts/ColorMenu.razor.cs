using System.Globalization;
using System.Text.RegularExpressions;
using Bfontb.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace Bfontb.Ui.Parts;

/// <summary>
/// Una tendina dei colori in alto, per il testo (Ink = true) o per lo sfondo dei testi di prova (non dell'interfaccia):
/// nella barra ce ne sono due, una accanto all'altra. I colori li tiene FontLibrary (InkColor, PaperColor);
/// App li passa al CSS come --spec-ink e --spec-paper.
/// </summary>
public partial class ColorMenu : IDisposable
{
    [Inject] private FontLibrary Lib { get; set; } = default!;
    [Inject] private BrowserBridge Bridge { get; set; } = default!;

    /// <summary>Versione dello stato dell'app (vedi FontLibrary.Version).</summary>
    [Parameter] public int Version { get; set; }
    /// <summary>true: il colore del testo; false: quello dello sfondo.</summary>
    [Parameter] public bool Ink { get; set; } = true;

    private string Label => Ink ? "Text" : "Background";
    private string? Current => Ink ? Lib.InkColor : Lib.PaperColor;

    // I colori pronti, dalle Human Interface Guidelines di Apple, tutti insieme in una griglia da 12 per riga: i 12 colori di
    // sistema in quattro righe, una per versione, dalla più chiara alla più scura; poi una scala di 12 grigi (Gray … Gray 6),
    // dal più chiaro al più scuro; infine nero, bianco e la casella del colore del tema.
    // Gli altri colori si trovano con le barre e restano nei recenti. Il nome serve al suggerimento e a chi usa un lettore di schermo
    private sealed record Swatch(string Name, string Hex);
    private sealed record PaletteRow(string Label, Swatch[] Swatches);

    // nero e bianco pieni: le tinte quasi nere e quasi bianche dell'app ci sono già fra i grigi (Gray 6 scuro e chiaro)
    private static readonly Swatch[] Neutrals = [new("Black", "#000000"), new("White", "#FFFFFF")];

    private static readonly string[] Names =
        ["Red", "Orange", "Yellow", "Green", "Mint", "Teal", "Cyan", "Blue", "Indigo", "Purple", "Pink", "Brown"];

    private static readonly Dictionary<(bool Dark, bool Contrast), string[]> Sets = new()
    {
        [(false, false)] = ["#FF383C", "#FF8D28", "#FFCC00", "#34C759", "#00C8B3", "#00C3D0", "#00C0E8", "#0088FF", "#6155F5", "#CB30E0", "#FF2D55", "#AC7F5E"],
        [(true, false)] = ["#FF4245", "#FF9230", "#FFD600", "#30D158", "#00DAC3", "#00D2E0", "#3CD3FE", "#0091FF", "#6D7CFF", "#DB34F2", "#FF375F", "#B78A66"],
        [(false, true)] = ["#E9152D", "#C55300", "#A16A00", "#008932", "#008575", "#008198", "#007EAE", "#1E6EF4", "#564ADE", "#B02FC2", "#E7124D", "#956D51"],
        [(true, true)] = ["#FF6165", "#FFA056", "#FEDF43", "#4AD968", "#54DFCB", "#3BDDEC", "#6DD9FF", "#5CB8FF", "#A7AAFF", "#EA8DFF", "#FF8AC4", "#DBA679"],
    };

    private static readonly string[] GrayNames = ["Gray", "Gray 2", "Gray 3", "Gray 4", "Gray 5", "Gray 6"];

    private static readonly Dictionary<(bool Dark, bool Contrast), string[]> Grays = new()
    {
        [(false, false)] = ["#8E8E93", "#AEAEB2", "#C7C7CC", "#D1D1D6", "#E5E5EA", "#F2F2F7"],
        [(true, false)] = ["#8E8E93", "#636366", "#48484A", "#3A3A3C", "#2C2C2E", "#1C1C1E"],
        [(false, true)] = ["#6C6C70", "#8E8E93", "#AEAEB2", "#BCBCC0", "#D8D8DC", "#EBEBF0"],
        [(true, true)] = ["#AEAEB2", "#7C7C80", "#545456", "#444446", "#363638", "#242426"],
    };

    // "Light", "Dark, increased contrast"…: nel suggerimento di ogni casella e nel nome di ogni riga
    private static string Variant(bool dark, bool contrast) => $"{(dark ? "Dark" : "Light")}{(contrast ? ", increased contrast" : "")}";

    // le quattro versioni dalla più chiara alla più scura: per ognuno dei 12 colori l'ordine è lo stesso (luminosità L*),
    // così ogni colonna della griglia è una scala dello stesso colore, dal più chiaro in alto al più scuro in basso
    private static readonly (bool Dark, bool Contrast)[] Variants = [(true, true), (true, false), (false, false), (false, true)];

    // 12 dei 20 grigi diversi di Apple (le quattro versioni ne ripetono alcuni), scelti perché i passi di luminosità (L*)
    // siano il più possibile uguali: una scala dal Gray 6 chiaro (#F2F2F7) al Gray 6 scuro (#1C1C1E)
    private static readonly string[] GrayScale =
        ["#F2F2F7", "#D8D8DC", "#C7C7CC", "#AEAEB2", "#8E8E93", "#7C7C80", "#6C6C70", "#636366", "#545456", "#3A3A3C", "#2C2C2E", "#1C1C1E"];

    // il nome di un grigio: il primo che ha quel codice, nell'ordine chiaro, scuro, chiaro e scuro a contrasto aumentato
    private static string GrayName(string hex) =>
        (from v in new[] { (false, false), (true, false), (false, true), (true, true) }
         let i = Array.FindIndex(Grays[v], g => string.Equals(g, hex, StringComparison.OrdinalIgnoreCase))
         where i >= 0
         select $"{GrayNames[i]} · {Variant(v.Item1, v.Item2)}").First();

    /// <summary>Le righe della griglia, da 12 caselle: quattro di colori (dalla versione più chiara), poi la scala dei grigi.</summary>
    private static readonly PaletteRow[] Rows =
    [
        .. Variants.Select(v => new PaletteRow($"Colors, {Variant(v.Dark, v.Contrast)}",
            Names.Zip(Sets[v], (n, h) => new Swatch($"{n} · {Variant(v.Dark, v.Contrast)}", h)).ToArray())),
        new("Grays, light to dark", GrayScale.Select(h => new Swatch(GrayName(h), h)).ToArray()),
    ];

    /// <summary>La riga dei grigi viene dopo le quattro dei colori (sopra ha un po' più di spazio).</summary>
    private const int FirstGrayRow = 4;

    // tutti i colori della griglia: non vanno mai nei recenti (i grigi rimasti fuori dalla scala sì)
    private static readonly HashSet<string> AllPresets =
        Rows.SelectMany(r => r.Swatches).Concat(Neutrals).Select(s => s.Hex).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private bool open;

    // aperto e chiuso dal Popover (clic, Esc, clic fuori); chiudendo si dimentica il colore del tema, che si rilegge alla
    // riapertura (il tema può cambiare)
    private void OnOpenChanged() { if (!open) { autoHex = null; wheelHex = null; } }

    // il riquadro compare nel livello sopra la pagina (BbPortalHost) dopo questo componente: pronto lui, si disegnano le barre
    private void OnPanelReady() { wheelHex = null; StateHasChanged(); }

    /// <summary>La freccia giù dopo l'icona del colore, nello spazio "Icon" del pulsante.</summary>
    private static readonly RenderFragment Caret = Icon.Of("expand_more");

    // un colore personalizzato (barre o codice) va subito nei recenti; uno della tavolozza no, è già lì
    private Task Remember(string c) => AllPresets.Contains(c) ? Task.CompletedTask : Lib.RememberColorAsync(c);

    // un colore pronto (tavolozza, recenti, tema): si sceglie e basta
    private Task PickReady(string? c) { Lib.EndColorEdit(); return Pick(c); }

    private Task Pick(string? c) => Ink ? Lib.SetColorsAsync(c, Lib.PaperColor) : Lib.SetColorsAsync(Lib.InkColor, c);

    // ---- barre HSL (tinta, saturazione, luminosità), sempre aperte: le disegna e le muove bfontb.js (colorWheel) ----
    private ElementReference wheelEl;
    private string? wheelHex;  // il colore da cui le barre sono partite o che hanno mandato per ultimo
    private DotNetObjectReference<ColorMenu>? selfRef;

    // senza un colore scelto le barre partono dal colore del tema (letto dal CSS all'apertura: chiaro o scuro)
    private string WheelStart => Current ?? autoHex ?? (Ink ? "#1C1C1E" : "#F2F2F7");

    /// <summary>Il colore del tema (auto): nero o bianco pieno per il testo (--spec-auto-ink), la carta della pagina per lo sfondo.</summary>
    private string? autoHex;

    // il colore mostrato nei campi del codice: quello scelto o, in grigio, quello del tema
    private string? ShownHex => Current ?? autoHex;

    /// <summary>Nel campo esadecimale: le sei cifre, senza il # (è già davanti).</summary>
    private string HexValue => ShownHex?.TrimStart('#') ?? "";

    private static readonly string[] ChannelNames = ["red", "green", "blue"];

    /// <summary>Il valore di un canale (0 rosso, 1 verde, 2 blu), da 0 a 255.</summary>
    private string Channel(int i) => ShownHex is { } h ? int.Parse(h.Substring(1 + i * 2, 2), NumberStyles.HexNumber).ToString(CultureInfo.InvariantCulture) : "";

    // un canale scritto a mano (o cambiato con le frecce): gli altri due restano com'erano; vuoto vale 0
    private async Task OnChannel(int i, ChangeEventArgs e)
    {
        if (ShownHex is not { } h) return;
        var raw = (e.Value?.ToString() ?? "").Trim();
        if (raw.Length > 0 && !int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out _)) return;
        var n = Math.Clamp(raw.Length == 0 ? 0 : int.Parse(raw, CultureInfo.InvariantCulture), 0, 255);
        var c = h[..(1 + i * 2)] + n.ToString("X2") + h[(3 + i * 2)..];
        if (string.Equals(c, Current, StringComparison.OrdinalIgnoreCase)) return;
        await Pick(c);
        await Remember(c);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!open) { wheelHex = null; return; }   // alla riapertura le barre sono nuove: si ridisegnano
        if (wheelEl.Context is null) return;      // il riquadro non c'è ancora (lo dice OnPanelReady)
        selfRef ??= DotNetObjectReference.Create(this);
        if (autoHex is null)
        {
            // il colore "auto" del tema in uso, per scriverlo nel campo e far partire le barre da lì
            try { autoHex = Normalize(await Bridge.CssColorAsync(Ink ? "--spec-auto-ink" : "--paper") ?? ""); } catch { }
            if (autoHex is not null) { StateHasChanged(); return; }
        }
        // si (ri)disegnano solo se il colore è cambiato da fuori (tavolozza, codice, scambio), non per quello mandato dalle barre
        var start = WheelStart;
        if (string.Equals(start, wheelHex, StringComparison.OrdinalIgnoreCase)) return;
        wheelHex = start;
        try { await Bridge.ColorWheelAsync(wheelEl, selfRef, start, Ink); } catch { }
    }

    [JSInvokable]
    public async Task OnWheel(string hex, bool isInk)
    {
        if (Normalize(hex) is not { } c) return;
        wheelHex = c;
        await Pick(c);
        await Remember(c);   // subito nei recenti (i ritocchi entro 6 secondi aggiornano lo stesso)
    }

    public void Dispose() => selfRef?.Dispose();

    // il codice esadecimale scritto a mano (vuoto: il colore del tema)
    private async Task OnCode(ChangeEventArgs e)
    {
        var raw = (e.Value?.ToString() ?? "").Trim();
        string? c = raw.Length == 0 ? null : (Normalize(raw) ?? FromRgb(raw));
        if (raw.Length > 0 && c is null) return;   // codice non valido: si lascia com'era
        if (c is null) { await PickReady(null); return; }
        await Pick(c);
        await Remember(c);
    }

    /// <summary>"232, 93, 158", "232 93 158" o "rgb(232, 93, 158)" → "#E85D9E"; null se non è un colore RGB.</summary>
    private static string? FromRgb(string s)
    {
        var m = Regex.Match(s, @"^\s*(?:rgb\s*\(\s*)?(\d{1,3})\s*[,\s]\s*(\d{1,3})\s*[,\s]\s*(\d{1,3})\s*\)?\s*$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var v = Enumerable.Range(1, 3).Select(i => int.Parse(m.Groups[i].Value)).ToArray();
        return v.Any(x => x > 255) ? null : $"#{v[0]:X2}{v[1]:X2}{v[2]:X2}";
    }

    /// <summary>"1a1a1a", "#1A1A1A", "#1a1" → "#1A1A1A"; null se non è un colore esadecimale.</summary>
    private static string? Normalize(string s)
    {
        s = s.TrimStart('#');
        if (Regex.IsMatch(s, "^[0-9a-fA-F]{3}$")) s = string.Concat(s.Select(ch => $"{ch}{ch}"));
        return Regex.IsMatch(s, "^[0-9a-fA-F]{6}$") ? "#" + s.ToUpperInvariant() : null;
    }


    /// <summary>Il rapporto di contrasto (WCAG) quando è sotto 3:1, cioè difficile da leggere; null se va bene o non si sa.</summary>
    private double? LowContrast
    {
        get
        {
            if (Lib.InkColor is not { } a || Lib.PaperColor is not { } b) return null;
            double la = Luminance(a), lb = Luminance(b);
            double ratio = (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
            return ratio < 3 ? ratio : null;
        }
    }

    private static double Luminance(string hex)
    {
        double Ch(int i)
        {
            double v = int.Parse(hex.Substring(1 + i * 2, 2), NumberStyles.HexNumber) / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Ch(0) + 0.7152 * Ch(1) + 0.0722 * Ch(2);
    }
}
