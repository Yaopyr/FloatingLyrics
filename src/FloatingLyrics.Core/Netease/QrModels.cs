namespace FloatingLyrics.Core.Netease;

public sealed record QrLoginSession(string Key, string QrContent);

public enum QrLoginState
{
    Waiting,
    Scanned,
    Confirmed,
    Expired,
    Failed,
}

public sealed record QrLoginStatus(QrLoginState State, string? Message = null);
