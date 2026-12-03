namespace Bfontb.Ui;

/// <summary>
/// La sezione aurea (φ ≈ 1,618), da cui partono le proporzioni dell'app: le schede della griglia sono rettangoli aurei
/// (larghi φ volte l'altezza) e «Aa» dentro la scheda va da 1/φ³ a 1/φ² della larghezza.
/// Gli stessi valori, per il CSS, sono in tokens.css (--phi).
/// </summary>
public static class Golden
{
    public const double Phi = 1.6180339887;

    /// <summary>1/φ² ≈ 0,382: la parte minore di un segmento diviso in sezione aurea, ripetuta due volte.</summary>
    public const double Minor2 = 1 / (Phi * Phi);

    /// <summary>1/φ³ ≈ 0,236.</summary>
    public const double Minor3 = Minor2 / Phi;

    /// <summary>L'altezza del rettangolo aureo largo <paramref name="width"/>.</summary>
    public static int Height(int width) => (int)Math.Round(width / Phi);
}
