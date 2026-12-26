using System.Text.RegularExpressions;
using Ciak.Core;

namespace Ciak.Tests;

public class LinguaTest
{
    // Parole italiane comuni che non esistono in inglese: una sola basta a segnalare una frase dimenticata.
    private static readonly Regex Italiano = new(@"[àèéìòù]|\b(il|lo|gli|una|uno|della|dello|delle|degli|dei|nella|nel|con|che|non|sono|questo|questa|pi[uù]|modello|modelli|cartella|fotogrammi|scheda|motore|seme|annulla|apri|aggiungi|rimuovi|genera|qualit[aà]|durata|formato|passi|manca|errore)\b", RegexOptions.IgnoreCase);
    // Nomi di file, cartelle e chiavi già salvati sul disco dell'utente: non si mostrano e non vanno cambiati.
    private static readonly string[] Interni = ["motore-", "motore.zip"];

    private static string Src([System.Runtime.CompilerServices.CallerFilePath] string p = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(p)!, ".."));

    [Fact]
    public void Nessun_testo_italiano_nell_interfaccia()
    {
        var trovati = new List<string>();
        foreach (var f in new[] { "Ciak.App", "Ciak.Core" }.SelectMany(d => Directory.EnumerateFiles(Path.Combine(Src(), d), "*", SearchOption.AllDirectories))
                     .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains(@"\obj\") && !f.Contains(@"\bin\")))
            foreach (var riga in File.ReadLines(f).Where(r => !r.TrimStart().StartsWith("//")))
                foreach (Match m in Regex.Matches(riga.Replace(@"\n", " "), "\"((?:[^\"\\\\]|\\\\.)*)\""))
                    if (Italiano.IsMatch(m.Groups[1].Value) && !Interni.Any(m.Groups[1].Value.StartsWith)) trovati.Add($"{Path.GetFileName(f)}: {m.Groups[1].Value}");
        Assert.True(trovati.Count == 0, string.Join("\n", trovati));
    }

    [Theory]
    [InlineData(Quality.Bozza, "Draft")] [InlineData(Quality.Veloce, "Fast")] [InlineData(Quality.Alta, "High")] [InlineData(Quality.Massima, "Maximum")]
    public void Nomi_delle_qualita(Quality q, string nome)
    {
        Assert.Equal(nome, q.Label());
        Assert.Contains(q.ToString(), System.Text.Json.JsonSerializer.Serialize(q, Json.Options)); // sul disco resta il nome di sempre
    }
}
