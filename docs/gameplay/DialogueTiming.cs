using System.Globalization;
using Npc.Autonomy;
using UnityEngine;

// Optional Unity display setting. Use the property from the game's settings toggle.
public sealed class DialogueTiming : MonoBehaviour
{
    private const string TimeKey = "NpcAutonomyKit.ShowResponseTime";
    private const string IndicatorKey = "NpcAutonomyKit.ShowModelIndicator";
    public DialogueDisplaySettings Display { get; } = new();

    public bool ShowModelIndicator
    {
        get => Display.ShowModelIndicator;
        set
        {
            Display.ShowModelIndicator = value;
            PlayerPrefs.SetInt(IndicatorKey, value ? 1 : 0);
        }
    }

    public bool ShowResponseTime
    {
        get => Display.ShowResponseTime;
        set
        {
            Display.ShowResponseTime = value;
            PlayerPrefs.SetInt(TimeKey, value ? 1 : 0);
        }
    }

    private void Awake()
    {
        Display.ShowResponseTime = PlayerPrefs.GetInt(TimeKey, 0) == 1;
        Display.ShowModelIndicator = PlayerPrefs.GetInt(IndicatorKey, 1) == 1;
    }

    // Captures and command line overrides leave the player's saved preference alone.
    public void SetForSession(bool enabled) => Display.ShowResponseTime = enabled;

    public string FormatTime(long elapsedMilliseconds) => ShowResponseTime
        ? (elapsedMilliseconds / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + "초"
        : "";
}
