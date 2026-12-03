using BlazorBlueprint.Components;
using Bfontb.Services;
using Bfontb.Ui;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// Un'unica istanza di ogni servizio per tutta la sessione nel browser.
builder.Services.AddSingleton<BrowserBridge>();
builder.Services.AddSingleton<FontLoader>();
builder.Services.AddSingleton<GlyphLoader>();
builder.Services.AddSingleton<AnalysisCache>();
builder.Services.AddSingleton<FontLibrary>();
builder.Services.AddSingleton<AnalysisRunner>();
// Blazor Blueprint: posizionamento dei riquadri, focus, finestre sopra la pagina (BbPortalHost in App.razor)
builder.Services.AddBlazorBlueprintComponents(configureTheme: o => o.PersistToLocalStorage = false);   // chiaro/scuro lo ricorda l'app (pf.theme)

await builder.Build().RunAsync();
