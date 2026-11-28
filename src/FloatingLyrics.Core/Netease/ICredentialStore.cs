namespace FloatingLyrics.Core.Netease;

public interface ICredentialStore
{
    IReadOnlyDictionary<string, string>? Load();

    void Save(IReadOnlyDictionary<string, string> cookies);

    void Clear();
}
