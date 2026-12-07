using Microsoft.Extensions.Time.Testing;
using Overtray.Core.Pairing;

namespace Overtray.Core.Tests;

public class PairingCodesTests
{
    [Fact]
    public void Create_ReturnsEightBase64UrlCharacters()
    {
        var codes = new PairingCodes();

        string code = codes.Create();

        Assert.Matches("^[A-Za-z0-9_-]{8}$", code);
    }

    [Fact]
    public void TryConsume_IsSingleUse()
    {
        var codes = new PairingCodes();
        string code = codes.Create();

        Assert.True(codes.TryConsume(code));
        Assert.False(codes.TryConsume(code));
    }

    [Fact]
    public void TryConsume_IsValidJustBeforeTwoMinutes()
    {
        var time = new FakeTimeProvider();
        var codes = new PairingCodes(time);
        string code = codes.Create();

        time.Advance(TimeSpan.FromMinutes(2) - TimeSpan.FromSeconds(1));

        Assert.True(codes.TryConsume(code));
    }

    [Fact]
    public void TryConsume_FailsWhenExpiredAtTwoMinutes()
    {
        var time = new FakeTimeProvider();
        var codes = new PairingCodes(time);
        string code = codes.Create();

        time.Advance(TimeSpan.FromMinutes(2));

        Assert.False(codes.TryConsume(code));
    }

    [Fact]
    public void Create_InvalidatesPreviousCode()
    {
        var codes = new PairingCodes();
        string first = codes.Create();

        string second = codes.Create();

        Assert.NotEqual(first, second);
        Assert.False(codes.TryConsume(first));
        Assert.True(codes.TryConsume(second));
    }

    [Fact]
    public void TryConsume_WrongCodeReturnsFalseAndKeepsCodeActive()
    {
        var codes = new PairingCodes();
        string code = codes.Create();

        Assert.False(codes.TryConsume(Differ(code)));
        Assert.True(codes.TryConsume(code));
    }

    [Fact]
    public void TryConsume_FourFailedAttemptsKeepCodeActive()
    {
        var codes = new PairingCodes();
        string code = codes.Create();
        string wrong = Differ(code);

        for (int i = 0; i < 4; i++)
        {
            Assert.False(codes.TryConsume(wrong));
        }

        Assert.True(codes.TryConsume(code));
    }

    [Fact]
    public void TryConsume_FiveFailedAttemptsInvalidateCode()
    {
        var codes = new PairingCodes();
        string code = codes.Create();
        string wrong = Differ(code);

        for (int i = 0; i < 5; i++)
        {
            Assert.False(codes.TryConsume(wrong));
        }

        Assert.False(codes.TryConsume(code));
    }

    [Fact]
    public void TryConsume_InvalidInputsCountAsFailedAttempts()
    {
        var codes = new PairingCodes();
        string code = codes.Create();

        Assert.False(codes.TryConsume(null));
        Assert.False(codes.TryConsume(""));
        Assert.False(codes.TryConsume("short"));
        Assert.False(codes.TryConsume("waytoolongcode"));
        Assert.False(codes.TryConsume("!!!!!!!!"));

        Assert.False(codes.TryConsume(code));
    }

    [Fact]
    public void TryConsume_WithoutActiveCodeReturnsFalse()
    {
        var codes = new PairingCodes();

        Assert.False(codes.TryConsume(null));
        Assert.False(codes.TryConsume(""));
        Assert.False(codes.TryConsume("AAAAAAAA"));
    }

    private static string Differ(string code)
    {
        char[] chars = code.ToCharArray();
        chars[0] = chars[0] == 'A' ? 'B' : 'A';
        return new string(chars);
    }

    [Fact]
    public void Consumed_IsRaisedOnlyOnSuccess()
    {
        var codes = new PairingCodes(new FakeTimeProvider());
        var raised = 0;
        codes.Consumed += () => raised++;
        string code = codes.Create();

        Assert.False(codes.TryConsume("wrong"));
        Assert.Equal(0, raised);
        Assert.True(codes.TryConsume(code));
        Assert.False(codes.TryConsume(code));
        Assert.Equal(1, raised);
    }
}
