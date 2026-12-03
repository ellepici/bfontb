using Microsoft.AspNetCore.Components;

namespace Bfontb.Ui.Parts;

/// <summary>Un filtro per caratteristica nella colonna di sinistra: larghezza fissa, pensata per numeri fino a quattro cifre.</summary>
public partial class FilterChip
{
    [Parameter, EditorRequired] public string Label { get; set; } = "";

    /// <summary>Famiglie che il filtro mostrerebbe (con la ricerca e gli altri filtri attivi); a zero, e spento, non si può premere.</summary>
    [Parameter] public int Count { get; set; }

    [Parameter] public bool Active { get; set; }
    [Parameter] public string? Title { get; set; }
    [Parameter] public EventCallback OnClick { get; set; }
}
