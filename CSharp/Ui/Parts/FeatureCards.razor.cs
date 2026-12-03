using Bfontb.Models;
using Microsoft.AspNetCore.Components;

namespace Bfontb.Ui.Parts;

/// <summary>
/// Le funzioni OpenType di uno stile come schede "prima → dopo" (frazioni 1/2 → ½, ordinali 1a → 1ª, set stilistici…).
/// L'esempio è quello classico della funzione, se il font ha quei caratteri e la funzione ne cambia almeno uno;
/// se no si prendono i caratteri che la funzione cambia davvero (i primi tre).
/// </summary>
public partial class FeatureCards
{
    [Parameter, EditorRequired] public IReadOnlyList<GlyphGroup> Features { get; set; } = [];

    /// <summary>I caratteri che il font ha (punti di codice dei blocchi Unicode).</summary>
    [Parameter, EditorRequired] public IReadOnlySet<int> Has { get; set; } = new HashSet<int>();

    /// <summary>Lo stile del testo nel font (famiglia, peso, corsivo), come nella griglia.</summary>
    [Parameter, EditorRequired] public string Css { get; set; } = "";

    [Parameter] public EventCallback<GlyphItem> OnPick { get; set; }

    /// <summary>Setting: la funzione accesa (il "dopo"); Off: spenta (il "prima"), anche le funzioni che il browser accende
    /// da solo (legature standard, alternative contestuali), altrimenti prima e dopo sarebbero uguali.</summary>
    private sealed record Card(string Tag, string Title, string Sample, string Setting, GlyphItem First)
    {
        public string Off => $"'{Tag}' 0";
    }

    private List<Card> Cards = [];
    private IReadOnlyList<GlyphGroup>? shownFor;

    // gli esempi classici, come nei cataloghi delle fonderie
    private static readonly Dictionary<string, string> Samples = new()
    {
        ["liga"] = "fi fl ff", ["dlig"] = "ct st", ["hlig"] = "st ct",
        ["smcp"] = "Small caps", ["c2sc"] = "ABC", ["pcap"] = "Petite", ["c2pc"] = "ABC", ["unic"] = "Unicase",
        ["case"] = "(A-Z)", ["titl"] = "TITLE",
        ["onum"] = "1234", ["lnum"] = "1234", ["pnum"] = "1110", ["tnum"] = "1110", ["zero"] = "0",
        ["frac"] = "1/2", ["numr"] = "123", ["dnom"] = "123",
        ["sups"] = "x2", ["subs"] = "H2O", ["sinf"] = "H2O", ["ordn"] = "1a",
    };

    protected override void OnParametersSet()
    {
        if (ReferenceEquals(shownFor, Features)) return;
        shownFor = Features;
        Cards = Features.Where(g => g.Items.Count > 0).Select(ToCard).Where(c => c.Sample.Trim().Length > 0).ToList();
    }

    private Card ToCard(GlyphGroup g)
    {
        var tag = g.Key.StartsWith('f') ? g.Key[1..] : g.Key;
        var first = g.Items[0];
        var setting = first.Feature ?? $"'{tag}' 1";
        // il nome lungo dei set stilistici ("Stylistic set 1 — Single-storey a"): in alto basta "Stylistic set 1"
        var title = g.Title.Split(" — ")[0];
        return new Card(tag, title, SampleFor(tag, g), setting, first);
    }

    private string SampleFor(string tag, GlyphGroup g)
    {
        // l'esempio classico vale se il font ha tutti i suoi caratteri e la funzione ne cambia almeno uno
        if (Samples.TryGetValue(tag, out var s)
            && s.Where(ch => ch != ' ').All(ch => Has.Contains(ch))
            && g.Items.Any(i => s.Contains(i.Text, StringComparison.Ordinal)))
            return s;
        // se no, i caratteri che la funzione cambia davvero, al massimo tre: prima le lettere dell'alfabeto di base, poi le altre
        // lettere, le cifre e il resto. Niente spazi, accenti da soli (senza una lettera sotto non si vedono bene) e caratteri
        // dell'area privata (non si possono scrivere: sono glifi del font senza un carattere vero). Se non resta niente, niente scheda
        var texts = g.Items.Select(i => i.Text).Distinct()
            .Where(t => t.Trim().Length > 0 && !t.Any(ch => ch is >= '\uE000' and <= '\uF8FF' || char.IsSurrogate(ch)) && !t.All(ch => char.GetUnicodeCategory(ch) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.EnclosingMark))
            .OrderBy(t => t.All(char.IsAscii) && t.Any(char.IsLetter) ? 0 : t.Any(char.IsLetter) ? 1 : t.Any(char.IsDigit) ? 2 : 3)
            .Take(3).ToList();
        var sample = texts.All(t => t.Length == 1) ? string.Concat(texts) : string.Join(" ", texts);
        // le forme per le maiuscole (case) si capiscono solo accanto a una maiuscola: "H:H", "H-H"
        return tag == "case" && sample.Length > 0 ? $"H{sample}H" : sample;
    }
}
