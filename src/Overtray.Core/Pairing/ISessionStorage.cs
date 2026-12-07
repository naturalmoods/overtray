namespace Overtray.Core.Pairing;

public interface ISessionStorage
{
    IReadOnlyList<string> Load();

    void Save(IReadOnlyList<string> hashes);
}
