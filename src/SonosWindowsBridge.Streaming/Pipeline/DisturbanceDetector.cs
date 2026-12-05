using System.Diagnostics;

namespace SonosWindowsBridge.Streaming.Pipeline;

/// <summary>Erkennt wiederholte Störungen: mehrere Abbrüche oder Aussetzer in kurzer Zeit. Threadsicher.</summary>
internal sealed class DisturbanceDetector
{
    private const int Threshold = 3;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    // Eine Störung meldet sich oft mehrfach (Stau, Abbruch, bis 10 s später Neuverbindung): nur einmal zählen.
    private static readonly TimeSpan Merge = TimeSpan.FromSeconds(15);

    private readonly Lock _gate = new();
    private readonly Queue<long> _events = new();
    private long _last;

    /// <summary>Wahr, sobald die Schwelle erreicht ist; danach wird neu gezählt.</summary>
    public bool Record()
    {
        lock (_gate)
        {
            if (_last != 0 && Stopwatch.GetElapsedTime(_last) < Merge)
            {
                return false;
            }

            _last = Stopwatch.GetTimestamp();
            while (_events.Count > 0 && Stopwatch.GetElapsedTime(_events.Peek()) > Window)
            {
                _events.Dequeue();
            }

            _events.Enqueue(_last);
            if (_events.Count < Threshold)
            {
                return false;
            }

            _events.Clear();
            return true;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _events.Clear();
            _last = 0;
        }
    }
}
