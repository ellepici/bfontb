using System.Text.RegularExpressions;
using Bfontb.Models;

namespace Bfontb.Services;

/// <summary>
/// I nomi degli stili nelle tendine (catalogo e pagina dello stile): gli stessi ovunque, e mai due uguali.
/// </summary>
public static partial class StyleLabels
{
    // parti dei nomi dei file che non distinguono niente: "VF", "Var", "Trial", "Web"…
    private static readonly HashSet<string> NoiseWords = new(StringComparer.OrdinalIgnoreCase) { "VF", "Var", "Trial", "Web", "Font", "Fonts", "Demo", "TRIAL" };

    // dove si divide il nome di un file in parole: spazi, trattini, trattini bassi e il passaggio da minuscola a maiuscola
    [GeneratedRegex(@"[\s_\-]+|(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex WordRe();

    // il segno di una copia che il Mac aggiunge al nome del file ("Thin-Trial (2).otf", "Thin copy.otf")
    [GeneratedRegex(@"^(\(\d+\)|copy|copia|kopie)$", RegexOptions.IgnoreCase)]
    private static partial Regex CopyRe();

    // la versione scritta nel font ("Version 2.100;Glyphs 3.2" → "2.100")
    [GeneratedRegex(@"\d+(\.\d+)+")]
    private static partial Regex VersionRe();

    /// <summary>Il nome di uno stile nella tendina e, se serve a distinguerlo, il formato del file (scritto in piccolo, a destra).</summary>
    public readonly record struct Name(string Text, string? Format);

    /// <summary>
    /// Se due stili si chiamano uguale (es. due file "Variable", Camera e Camera Plain), davanti al nome si mette quello che
    /// distingue i loro file ("Plain Variable"). Se i file si chiamano uguale e cambia solo il formato (Americana-Bold.otf e
    /// Americana-Bold.ttf), il nome resta "Bold" e accanto, in piccolo, c'è il formato: OTF, TTF. Due copie dello stesso
    /// stile nello stesso formato si distinguono per la versione del font o, se manca, per il segno di copia del file ("(2)").
    /// </summary>
    public static Dictionary<FontStyle, Name> Distinct(IReadOnlyCollection<FontStyle> styles)
    {
        var names = styles.ToDictionary(s => s, s => s.Label);
        var copies = new Dictionary<FontStyle, string>();
        foreach (var same in styles.GroupBy(s => s.Label).Where(g => g.Count() > 1))
        {
            // si confrontano parole intere, non lettere ("ArizonaSans" e "ArizonaSerif" hanno in comune "Arizona", non "ArizonaS")
            var words = same.Select(s => WordRe().Split(Path.GetFileNameWithoutExtension(s.FileName)).Where(w => w.Length > 0).ToArray()).ToList();
            int pre = 0, suf = 0, min = words.Min(x => x.Length);
            while (pre < min && words.All(x => string.Equals(x[pre], words[0][pre], StringComparison.OrdinalIgnoreCase))) pre++;
            while (suf < min - pre && words.All(x => string.Equals(x[^(suf + 1)], words[0][^(suf + 1)], StringComparison.OrdinalIgnoreCase))) suf++;
            foreach (var (s, w) in same.Zip(words))
            {
                // le parole che restano ("Normal Variable VF"), senza quelle già nel nome dello stile e le sigle di servizio
                // né le abbreviazioni di una parola del nome ("Ita" per Italic, "Obl" per Oblique)
                var labelWords = s.Label.Split(' ');
                // il segno di una copia non è un nome: si tiene da parte, serve solo se non c'è altro per distinguere i due file
                if (w[pre..^suf].FirstOrDefault(x => CopyRe().IsMatch(x)) is { } copy) copies[s] = copy;
                var part = string.Join(" ", w[pre..^suf].Where(x => !NoiseWords.Contains(x) && !CopyRe().IsMatch(x)
                    && !(x.Length >= 2 && !x.All(char.IsUpper) && labelWords.Any(l => l.StartsWith(x, StringComparison.OrdinalIgnoreCase)))));
                if (part.Length > 0) names[s] = part + " " + s.Label;
            }
        }
        // ancora uguali e nello stesso formato: due versioni dello stesso stile (es. "Thin-Trial.otf" e "Thin-Trial (2).otf",
        // scaricati in anni diversi). Le distingue la versione scritta nel font ("Thin · v2.100"), se si conosce ed è diversa;
        // se no il segno di copia del nome del file ("Thin (2)")
        foreach (var same in styles.GroupBy(s => names[s]).Where(g => g.Count() > 1 && g.Select(Format).Distinct(StringComparer.Ordinal).Count() == 1).ToList())
        {
            var versions = same.Select(s => s.Info?.Version is { } v && VersionRe().Match(v) is { Success: true } m ? m.Value : null).ToList();
            bool byVersion = versions.All(v => v is not null) && versions.Distinct(StringComparer.Ordinal).Count() == same.Count();
            foreach (var (s, v) in same.Zip(versions))
            {
                if (byVersion) names[s] += " · v" + v;
                else if (copies.TryGetValue(s, out var c)) names[s] += c.StartsWith('(') ? " " + c : " (" + c.ToLowerInvariant() + ")";
            }
        }
        // ancora uguali: lo stesso stile in due formati
        var result = names.ToDictionary(kv => kv.Key, kv => new Name(kv.Value, null));
        foreach (var same in styles.GroupBy(s => names[s]).Where(g => g.Count() > 1))
        {
            var formats = same.Select(Format).ToList();
            if (formats.Distinct(StringComparer.Ordinal).Count() < 2) continue;
            foreach (var (s, f) in same.Zip(formats)) result[s] = new Name(names[s], f);
        }
        return result;
    }

    /// <summary>Il formato del file, in maiuscolo: OTF, TTF, WOFF2…</summary>
    public static string Format(FontStyle s) => Path.GetExtension(s.FileName).TrimStart('.').ToUpperInvariant();
}
