using Microsoft.AspNetCore.Components;

namespace Bfontb.Ui.Parts;

/// <summary>Icona Material Symbols per nome, come si chiama nella libreria (es. "settings", "format_italic", "expand_more").</summary>
public partial class Icon
{
    [Parameter, EditorRequired] public string Name { get; set; } = "";
    [Parameter] public string? Class { get; set; }

    // la freccia giù delle tendine ha anche "chev": si gira quando il suo menu è aperto (bb-setup.css), ovunque sia
    private string Css => "ph" + (Name == "expand_more" ? " chev" : "") + (Class is null ? "" : " " + Class);

    /// <summary>L'icona come frammento, per gli spazi "Icon" dei componenti Blazor Blueprint (dove il tag &lt;Icon&gt; si confonderebbe con il loro parametro).</summary>
    public static RenderFragment Of(string name) => b =>
    {
        b.OpenComponent<Icon>(0);
        b.AddAttribute(1, nameof(Name), name);
        b.CloseComponent();
    };
}
