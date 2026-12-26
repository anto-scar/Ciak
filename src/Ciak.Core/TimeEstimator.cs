namespace Ciak.Core;

/// <summary>
/// Stima quanto manca misurando i passi del video in corso. Durante la generazione non sa ancora quanto dureranno i fotogrammi:
/// in quel caso <see cref="FramesExcluded"/> è vero e chi mostra la stima deve dirlo.
/// </summary>
public sealed class TimeEstimator
{
    private GenStage _stage = GenStage.Avvio;
    private int _segment = 1, _segments = 1, _done, _firstDone, _total;
    private double _start, _first, _last;       // inizio del passaggio, fine del primo passo, fine dell'ultimo
    private double? _model, _frames;            // durata dei due passaggi nell'ultima parte completata

    public bool FramesExcluded => _stage == GenStage.Modello && _frames is null;

    public void Update(double now, GenProgress p)
    {
        if (p.Stage != _stage || p.Segment != _segment)
        {
            if (_stage == GenStage.Modello && p.Stage == GenStage.Fotogrammi) _model = now - _start;
            // Tornare all'avvio nella stessa parte vuol dire che il motore ci riprova: quella durata non vale.
            if (_stage == GenStage.Fotogrammi && (p.Stage != GenStage.Avvio || p.Segment != _segment)) _frames = now - _start;
            (_stage, _start, _done, _total) = (p.Stage, now, 0, 0);
        }
        (_segment, _segments, _total) = (p.Segment, p.Segments, p.Total ?? _total);
        int done = p.Done ?? 0;
        if (done <= _done) return;
        if (_done == 0) (_first, _firstDone) = (now, done);
        (_done, _last) = (done, now);
    }

    /// <summary>Durata di un passo o di un riquadro. Il primo comprende il caricamento dei pesi: appena ce n'è un altro non conta più.</summary>
    private double? Unit() => _done == 0 ? null : _done > _firstDone ? (_last - _first) / (_done - _firstDone) : (_last - _start) / _done;

    /// <summary>Secondi che mancano, null se non c'è ancora niente su cui basarsi.</summary>
    public double? Remaining(double now)
    {
        if (_stage is not (GenStage.Modello or GenStage.Fotogrammi) || _total == 0 || Unit() is not { } unit) return null;
        // Se il passo in corso dura più del previsto la stima si ferma, non diventa negativa.
        double here = Math.Max(0, unit * (_total - _done) - (now - _last));
        int parts = _segments - _segment;
        double model = _stage == GenStage.Modello ? unit * _total : _model ?? 0, frames = _stage == GenStage.Fotogrammi ? unit * _total : _frames ?? 0;
        return here + (_stage == GenStage.Modello ? frames : 0) + parts * (model + frames);
    }
}
