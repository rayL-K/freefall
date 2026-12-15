namespace Freefall.Core;

public static class FreefallConstants
{
    public const string Version = "0.2.0";
    public const string ClientName = "Freefall.Win/0.2";
    public const long EventTag = 0x05C7_D1FE;
    public const string DefaultBrainUrl = "ws://127.0.0.1:8765/v1/session";
    public static readonly string[] Capabilities = ["ax.query", "live", "voice.out"];
}
