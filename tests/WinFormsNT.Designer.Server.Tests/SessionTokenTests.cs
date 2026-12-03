// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.Server.Hosting;

namespace WinFormsNT.Designer.Server.Tests;

public class SessionTokenTests
{
    private const string HostToken = "0123456789abcdef0123456789abcdef-host";

    [Fact]
    public void Standalone_GeneratesAStrongTokenWhenNoneIsGiven()
    {
        SessionToken a = SessionToken.Resolve(HostKind.Standalone, null, out string? error)!;
        SessionToken b = SessionToken.Resolve(HostKind.Standalone, "", out _)!;

        Assert.Null(error);
        Assert.True(a.Generated);
        Assert.True(a.Value.Length >= 43, a.Value);
        Assert.Matches("^[A-Za-z0-9_-]+$", a.Value);
        Assert.NotEqual(a.Value, b.Value);
    }

    [Fact]
    public void HostToken_IsUsedAsGiven()
    {
        SessionToken token = SessionToken.Resolve(HostKind.VSCode, HostToken, out _)!;

        Assert.False(token.Generated);
        Assert.Equal(HostToken, token.Value);
    }

    [Fact]
    public void IdeHosts_RequireAToken()
    {
        Assert.Null(SessionToken.Resolve(HostKind.Rider, null, out string? error));
        Assert.Contains(SessionToken.EnvironmentVariable, error);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("0123456789abcdef0123456789abcdef with space")]
    [InlineData("0123456789abcdef0123456789abcdefé")]
    public void WeakOrUnprintableTokens_AreRejected(string value)
    {
        Assert.Null(SessionToken.Resolve(HostKind.Standalone, value, out string? error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Matches_OnlyTheExactToken()
    {
        SessionToken token = SessionToken.Resolve(HostKind.VSCode, HostToken, out _)!;

        Assert.True(token.Matches(HostToken));
        Assert.False(token.Matches(HostToken + "x"));
        Assert.False(token.Matches(HostToken[..^1]));
        Assert.False(token.Matches(""));
        Assert.False(token.Matches(null));
    }

    [Fact]
    public void ToString_DoesNotRevealTheToken()
    {
        SessionToken token = SessionToken.Resolve(HostKind.VSCode, HostToken, out _)!;

        Assert.DoesNotContain(HostToken, token.ToString(), StringComparison.Ordinal);
    }
}
