using System.Globalization;
using Bfontb.Models;
using Microsoft.AspNetCore.Components;

namespace Bfontb.Ui.Parts;

/// <summary>Una riga di prova dell'elenco: nome, crediti, stella e il testo nel font (caricato quando serve, vedi LazyFont).</summary>
public partial class SpecimenRow
{
    [Parameter, EditorRequired] public FontStyle Style { get; set; } = default!;
    [Parameter, EditorRequired] public string Family { get; set; } = "";
    [Parameter] public string? Title { get; set; }
    [Parameter] public string? Extra { get; set; }

    /// <summary>Nella pagina di una famiglia: autore e anno già scritti accanto al nome della famiglia (uguali per tutti), qui non si ripetono.</summary>
    [Parameter] public bool HideAuthor { get; set; }
    [Parameter] public bool HideYear { get; set; }
    [Parameter] public bool FamilyLink { get; set; }

    /// <summary>Il testo del collegamento alla famiglia (la variante, mentre si cerca); null = il nome della famiglia.</summary>
    [Parameter] public string? LinkText { get; set; }

    /// <summary>La sezione della pagina della famiglia a cui porta il collegamento (la variante).</summary>
    [Parameter] public string? Anchor { get; set; }
    /// <summary>Nel catalogo: la lettera della famiglia, per accendere l'alfabeto a sinistra mentre si scorre.</summary>
    [Parameter] public string? Letter { get; set; }

    /// <summary>Nel catalogo: gli stili della variante tra cui scegliere quello da mostrare (Regular, Book, Bold…).</summary>
    [Parameter] public IReadOnlyList<DropdownOption>? StyleOptions { get; set; }

    /// <summary>Scelto un altro stile nella tendina (il suo percorso).</summary>
    [Parameter] public EventCallback<string> OnStyle { get; set; }

    /// <summary>Nel catalogo: il pulsante del nome con le varianti della famiglia (vuoto: un pulsante che apre la famiglia).</summary>
    [Parameter] public IReadOnlyList<DropdownOption>? VariantOptions { get; set; }
    [Parameter] public string? Variant { get; set; }
    [Parameter] public EventCallback<string> OnVariant { get; set; }

    private bool HasVariants => VariantOptions is { Count: > 0 };

    // nel pulsante della tendina dello stile: il nome dello stile mostrato
    private string StyleLabel => StyleOptions?.FirstOrDefault(o => o.Value == PickValue)?.Label ?? PickValue;

    // le icone nostre negli spazi "Icon" dei componenti Blazor Blueprint
    private static RenderFragment Ico(string name) => Icon.Of(name);

    // nel pulsante del nome: la variante mostrata (se non è quella con il nome della famiglia); il clic apre la famiglia lì
    private string? VariantName => VariantOptions is { Count: > 0 } && Variant is { Length: > 0 } v ? v : null;
    private void OpenFamily() =>
        Lib.OpenFamily(Family, VariantName is { } v && v != Family ? Services.FontLibrary.VariantAnchor(v) : Anchor);

    /// <summary>Nel catalogo: i formati dei file della riga (OTF, TTF, WOFF2…) e quello scelto, nel pulsante accanto alla tendina.</summary>
    [Parameter] public IReadOnlyList<string>? Formats { get; set; }
    [Parameter] public string? Format { get; set; }
    [Parameter] public EventCallback<string> OnFormat { get; set; }


    protected override FontStyle LazyStyle => Style;

    /// <summary>Nel catalogo e nella pagina della famiglia: i font variabili si animano lungo l'asse del peso (vedi CanAnimate).</summary>
    [Parameter] public bool AnimateWeight { get; set; }

    /// <summary>Nel catalogo: un variabile con il corsivo dentro (slnt/ital) si mostra inclinato (scelto in tendina, o con Italic acceso).</summary>
    [Parameter] public bool Slant { get; set; }

    // la scelta attuale nella tendina: il percorso, più il segno del corsivo se il variabile è inclinato
    private string PickValue => Style.Path + (Slant && Style.SlantsToItalic ? FontStyle.ItalicMark : "");

    private string? SlantSetting => Slant && Style.Status == LoadStatus.Ready ? Style.ItalicVariation : null;

    private bool paused;

    private bool CanAnimate => AnimateWeight && Style.Status == LoadStatus.Ready && Style.Info is { WghtMin: not null, WghtMax: not null };

    // nei font variabili l'intervallo del peso letto dal file prende il posto del valore unico ("weight 300–700")
    private string? ExtraText => CanAnimate && Extra is not null
        ? Extra.Replace($"weight ~{Style.Weight}", $"weight {Style.Info!.WghtMin:0}–{Style.Info.WghtMax:0}")
        : Extra;

    // ---- variante variabile nel catalogo: il peso si sceglie tra sei valori dell'asse o si scrive ----

    /// <summary>Nel catalogo, la riga di una variante variabile: la chiave con cui si ricorda il peso scelto (null: riga normale).</summary>
    [Parameter] public string? WeightKey { get; set; }

    private int? ChosenWeight => WeightKey is not null && Lib.CatalogWeights.TryGetValue(WeightKey, out var w) ? w : null;

    // l'intervallo del peso letto dal file (si conosce quando il file è caricato)
    private (int Min, int Max)? Range => Style.Info is { WghtMin: { } a, WghtMax: { } b } && b > a ? ((int)Math.Round(a), (int)Math.Round(b)) : null;

    /// <summary>Sei pesi: il più sottile, il più spesso e quattro in mezzo, a passi uguali.</summary>
    private IReadOnlyList<DropdownOption> WeightOptions => Range is { } r
        ? Enumerable.Range(0, 6).Select(i => (int)Math.Round(r.Min + (r.Max - r.Min) * i / 5.0)).Distinct()
            .Select(w => new DropdownOption(w.ToString(CultureInfo.InvariantCulture), w.ToString(CultureInfo.InvariantCulture))).ToList()
        : [];

    // scritto a mano: un numero, portato dentro l'intervallo del font
    private string? ParseWeight(string text) =>
        Range is { } r && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? Math.Clamp((int)Math.Round(v), r.Min, r.Max).ToString(CultureInfo.InvariantCulture) : null;

    // nel campo: il peso scelto o, mentre il testo si anima, l'intervallo ("100–900"); prima che il file sia letto, "Variable"
    private string FormatWeight(string v) => v.Length > 0 ? v : Range is { } r ? $"{r.Min}–{r.Max}" : "Variable";

    // il campo largo quanto il suo testo più lungo ("200–1000", "Variable"), così non si taglia e non cambia misura scegliendo un peso
    private string WeightFieldWidth => $"{Math.Max(FormatWeight("").Length, 4) + 0.6:0.0}ch".Replace(',', '.');

    // scritto nel campo: un numero dentro l'intervallo diventa il peso scelto; altrimenti il campo torna com'era (wKey lo ridisegna)
    private int wKey;
    private void OnWeightText(string? text)
    {
        if (ParseWeight(text ?? "") is string v) OnWeight(v);
        wKey++;
    }

    private void OnWeight(string v)
    {
        if (WeightKey is null || !int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var w)) return;
        Lib.CatalogWeights[WeightKey] = w;
    }

    // fermo: in pausa o con un peso scelto. Il tasto play riparte dall'animazione (e dimentica il peso scelto)
    private bool Still => paused || ChosenWeight is not null;
    private void ToggleAnim()
    {
        if (WeightKey is not null && ChosenWeight is not null) { Lib.CatalogWeights.Remove(WeightKey); paused = false; return; }
        paused = !paused;
    }

    private string AnimClass => !CanAnimate || ChosenWeight is not null ? "" : paused ? " vf-anim paused" : " vf-anim";

    private string AnimStyle => CanAnimate
        ? $";--wmin:{Style.Info!.WghtMin!.Value.ToString(CultureInfo.InvariantCulture)};--wmax:{Style.Info.WghtMax!.Value.ToString(CultureInfo.InvariantCulture)}" + SlantStyle
        : SlantStyle;

    // il corsivo del variabile: fermo nell'impostazione del testo, e nell'animazione insieme al peso (--vfx, vedi specimens.css)
    // con un peso scelto (variante variabile nel catalogo) il testo sta fermo su quel punto dell'asse, insieme al corsivo
    private string SlantStyle => ChosenWeight is { } w && Range is not null
        ? $";font-variation-settings:'wght' {w}{(SlantSetting is { } sv ? ", " + sv : "")}"
        : SlantSetting is { } v ? $";font-variation-settings:{v};--vfx:, {v}" : "";

    private const string ErrorText = "This file doesn’t open in the browser (unsupported format or damaged).";


    private string SpecClass => Lib.SampleIsCharacters && Style.Status != LoadStatus.Error ? LoadClass + " chars" : LoadClass;

    private string SpecStyle => Style.Status == LoadStatus.Error
        ? ""
        : $"{Style.Css};font-size:{Lib.Size}px;letter-spacing:{(Lib.Tracking / 1000.0).ToString(CultureInfo.InvariantCulture)}em";

    private string SpecText => Style.Status == LoadStatus.Error ? ErrorText : Lib.TextFor(Family);

    private void Open()
    {
        Lib.OpenStyle(Style, Family);
    }
}
