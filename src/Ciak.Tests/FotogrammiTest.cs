using Ciak.Core;

namespace Ciak.Tests;

public class FotogrammiTest
{
    // Tabella della specifica, punto 5.
    [Theory]
    [InlineData(2, 49, 49, 56)]
    [InlineData(3, 73, 73, 73)]
    [InlineData(5, 121, 121, 124)]
    public void Valori_della_specifica(int s, int wan, int ltx, int h3)
    {
        Assert.Equal(wan, Frames.Plan(Finti.Ricetta("wan22-ti2v-5b"), s, 24).TotalFrames);
        Assert.Equal(ltx, Frames.Plan(Finti.Ricetta("ltx25-dev"), s, 24).TotalFrames);
        Assert.Equal(h3, Frames.Plan(Finti.Ricetta("minimax-h3-fl2va"), s, 24).TotalFrames);
    }

    [Fact]
    public void Dieci_secondi_sono_due_spezzoni_e_241_fotogrammi()
    {
        var p = Frames.Plan(Finti.Ricetta("wan22-ti2v-5b"), 10, 0);
        Assert.Equal(24, p.Fps);
        Assert.Equal([121, 121], p.Segments);
        Assert.Equal(241, p.TotalFrames);
    }

    [Fact]
    public void Ogni_piano_e_valido_per_tutte_le_ricette_e_durate()
    {
        foreach (var r in Finti.Ricette().Where(r => r.IsVideo))
            for (int s = 1; s <= 30; s++)
                foreach (int fps in new[] { 0, 16, 24 })
                {
                    var p = Frames.Plan(r, s, fps); var c = r.Constraints;
                    Assert.All(p.Segments, f => { Assert.Equal(0, (f - c.FrameOffset) % c.FrameStep); Assert.InRange(f, c.MinFrames, Frames.MaxSegment(r, p.Fps)); });
                    Assert.True(p.Segments.Sum() - (p.Segments.Count - 1) >= p.TotalFrames, $"{r.Id} {s}s {fps}fps");
                    if (!r.CanChain) Assert.Single(p.Segments);
                    if (r.CanChain) Assert.InRange(p.TotalFrames, s * p.Fps, s * p.Fps + c.FrameStep);
                }
    }

    [Fact] public void Fps_fisso_della_ricetta_vince() => Assert.Equal(24, Frames.Fps(Finti.Ricetta("minimax-h3-fl2va"), 16));
    [Fact] public void Fps_nativo_se_non_scelto() => Assert.Equal((16, 24), (Frames.Fps(Finti.Ricetta("wan21-t2v"), 0), Frames.Fps(Finti.Ricetta("wan22-ti2v-5b"), 0)));

    [Fact]
    public void Arrotondamento_e_limiti()
    {
        var c = new VideoConstraints { FrameStep = 4, FrameOffset = 1, FrameRounding = "floor", MinFrames = 9, MaxFrames = 50 };
        Assert.Equal((45, 9, 49), (Frames.Align(48, c), Frames.Align(2, c), Frames.Align(500, c)));
    }
}
