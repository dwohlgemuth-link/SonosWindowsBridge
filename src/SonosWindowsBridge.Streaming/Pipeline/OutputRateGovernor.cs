namespace SonosWindowsBridge.Streaming.Pipeline;

public enum GovernorAction
{
    Wait,
    Send,
    Drop,
    Silence
}

/// <summary>
/// Hält die gesendete Medienzeit im Fenster um "Wanduhr + Puffer": fehlt Material, wird Stille eingesetzt;
/// läuft die Quelle voraus (Taktdrift), wird verworfen. Alle Zeiten stammen von derselben monotonen Uhr.
/// </summary>
public sealed class OutputRateGovernor
{
    private static readonly TimeSpan MaxDeficit = TimeSpan.FromSeconds(2);

    private TimeSpan _start;
    private TimeSpan _sent;

    public OutputRateGovernor(TimeSpan now) => _start = now;

    /// <summary>Um so viel ist der Strom der Echtzeit voraus.</summary>
    public TimeSpan Lead(TimeSpan now) => _sent - (now - _start);

    public GovernorAction Decide(TimeSpan now, TimeSpan buffer, bool hasData)
    {
        var lead = Lead(now);
        if (lead < -MaxDeficit)
        {
            // Nach Standby o. Ä. nicht sekundenlang Stille nachschieben.
            _start = now - _sent;
            lead = TimeSpan.Zero;
        }

        var tolerance = TimeSpan.FromMilliseconds(Math.Clamp(buffer.TotalMilliseconds / 2, 30, 200));

        if (hasData)
        {
            return lead > buffer + tolerance ? GovernorAction.Drop : GovernorAction.Send;
        }

        return lead < buffer - tolerance ? GovernorAction.Silence : GovernorAction.Wait;
    }

    public void Commit(TimeSpan duration) => _sent += duration;
}
