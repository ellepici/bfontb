using Microsoft.AspNetCore.Components;

namespace Bfontb.Ui.Parts;

/// <summary>Tendina Blazor Blueprint per scegliere un valore tra quelli dati (variante e stile nella pagina dello stile).</summary>
public partial class PickMenu
{
    [Parameter, EditorRequired] public IReadOnlyList<DropdownOption> Options { get; set; } = [];
    [Parameter] public string Value { get; set; } = "";
    [Parameter] public bool Disabled { get; set; }
    [Parameter] public EventCallback<string> OnChange { get; set; }

    /// <summary>Che cosa si sceglie ("Variant", "Style"): per chi usa un lettore di schermo, insieme alla scelta attuale.</summary>
    [Parameter] public string What { get; set; } = "";

    private bool KnownValue => Options.Any(o => o.Value == Value);
    private string CurrentLabel => Options.FirstOrDefault(o => o.Value == Value)?.Label ?? Value;
}
