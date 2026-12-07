using System.Security.Cryptography;
using System.Text;
using Overtray.Core.Pairing;

namespace Overtray.Core.Tests;

public class SessionStoreTests
{
    [Fact]
    public void CreateSession_ReturnsBase64UrlTokenAndStoresSession()
    {
        var store = new SessionStore(new InMemorySessionStorage());

        string token = store.CreateSession();

        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
        Assert.True(store.HasSession);
    }

    [Fact]
    public void Validate_AcceptsCreatedTokenAndRejectsOthers()
    {
        var store = new SessionStore(new InMemorySessionStorage());
        string token = store.CreateSession();

        Assert.True(store.Validate(token));
        Assert.False(store.Validate(token + "x"));
        Assert.False(store.Validate("not-a-token"));
        Assert.False(store.Validate(""));
        Assert.False(store.Validate(null));
    }

    [Fact]
    public void Storage_ContainsOnlySha256HashOfToken()
    {
        var storage = new InMemorySessionStorage();
        var store = new SessionStore(storage);

        string token = store.CreateSession();

        string stored = Assert.Single(storage.Load());
        Assert.Matches("^[0-9a-f]{64}$", stored);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token))), stored);
        Assert.NotEqual(token, stored);
    }

    [Fact]
    public void CreateSession_ReplacesPreviousSessionAndRaisesRevokedOnce()
    {
        var storage = new InMemorySessionStorage();
        var store = new SessionStore(storage);
        string first = store.CreateSession();

        int revoked = 0;
        bool hadSessionInHandler = false;
        store.Revoked += () =>
        {
            revoked++;
            hadSessionInHandler = store.HasSession;
        };

        string second = store.CreateSession();

        Assert.Equal(1, revoked);
        Assert.True(hadSessionInHandler);
        Assert.False(store.Validate(first));
        Assert.True(store.Validate(second));
        Assert.Single(storage.Load());
    }

    [Fact]
    public void CreateSession_DoesNotRaiseRevokedWithoutPreviousSession()
    {
        var store = new SessionStore(new InMemorySessionStorage());

        int revoked = 0;
        store.Revoked += () => revoked++;

        store.CreateSession();

        Assert.Equal(0, revoked);
    }

    [Fact]
    public void RevokeAll_ClearsSessionPersistsAndRaisesRevoked()
    {
        var storage = new InMemorySessionStorage();
        var store = new SessionStore(storage);
        string token = store.CreateSession();

        int revoked = 0;
        bool hadSessionInHandler = true;
        store.Revoked += () =>
        {
            revoked++;
            hadSessionInHandler = store.HasSession;
        };

        store.RevokeAll();

        Assert.Equal(1, revoked);
        Assert.False(hadSessionInHandler);
        Assert.False(store.HasSession);
        Assert.False(store.Validate(token));
        Assert.Empty(storage.Load());
    }

    [Fact]
    public void RevokeAll_WithoutSessionDoesNotRaiseRevoked()
    {
        var storage = new InMemorySessionStorage();
        var store = new SessionStore(storage);

        bool revoked = false;
        store.Revoked += () => revoked = true;

        store.RevokeAll();

        Assert.False(revoked);
        Assert.Empty(storage.Load());
    }

    [Fact]
    public void Constructor_LoadsStoredHashSoTokenStillValidates()
    {
        var storage = new InMemorySessionStorage();
        string token = new SessionStore(storage).CreateSession();

        var reloaded = new SessionStore(storage);

        Assert.True(reloaded.HasSession);
        Assert.True(reloaded.Validate(token));
        Assert.False(reloaded.Validate("another-token"));
    }

    [Fact]
    public void Constructor_IgnoresMalformedStoredEntries()
    {
        var storage = new InMemorySessionStorage();
        var store = new SessionStore(storage);
        string token = store.CreateSession();
        string valid = Assert.Single(storage.Load());

        storage.Save([new string('A', 64), valid[..63], valid + "0", "not hex", string.Empty]);
        var malformed = new SessionStore(storage);

        Assert.False(malformed.HasSession);
        Assert.False(malformed.Validate(token));

        storage.Save([new string('A', 64), valid]);
        var mixed = new SessionStore(storage);

        Assert.True(mixed.HasSession);
        Assert.True(mixed.Validate(token));
    }
}
