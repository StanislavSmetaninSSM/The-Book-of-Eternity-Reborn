namespace BookOfEternityClient.Core;

internal static class BrowserAcceptedHistoryScan
{
    internal sealed record Prefix(long Bytes, string Sha256);

    internal static bool VerifyStory(Stream source, long length, Prefix? original, Prefix accepted, string rowJson,
        string actionId, string generation, string action, int turn) => false;
}
