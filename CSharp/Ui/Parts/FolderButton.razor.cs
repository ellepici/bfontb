using Bfontb.Services;
using Microsoft.AspNetCore.Components;

namespace Bfontb.Ui.Parts;

/// <summary>Il pulsante della cartella aperta in alto a destra, con la finestra per cambiarla.</summary>
public partial class FolderButton
{
    [Inject] private FontLibrary Lib { get; set; } = default!;

    /// <summary>Versione dello stato dell'app (vedi FontLibrary.Version).</summary>
    [Parameter] public int Version { get; set; }

    private bool open;
    private object? shownFiles;

    /// <summary>Il nome della cartella aperta (accorciato se è lungo: per intero resta nel suggerimento), o l'invito ad aprirne una.</summary>
    private string Label => Lib.IsDemo ? "Open folder" : Lib.RootName.Length > 28 ? Lib.RootName[..26].TrimEnd() + "…" : Lib.RootName;

    /// <summary>La nostra icona nello spazio "Icon" del pulsante (lì un tag &lt;Icon&gt; indicherebbe lo spazio stesso).</summary>
    private static readonly RenderFragment FolderIcon = b =>
    {
        b.OpenComponent<Icon>(0);
        b.AddAttribute(1, nameof(Icon.Name), "folder");
        b.CloseComponent();
    };

    // è arrivata un'altra cartella (anche con lo stesso nome): la finestra si chiude
    protected override void OnParametersSet()
    {
        if (!ReferenceEquals(Lib.Files, shownFiles)) { shownFiles = Lib.Files; open = false; }
    }
}
