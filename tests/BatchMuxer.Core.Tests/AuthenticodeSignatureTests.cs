using Xunit;
using BatchMuxer.Core;

namespace BatchMuxer.Core.Tests;

public class AuthenticodeSignatureTests
{
    [Fact]
    public void TrustedAndrewRostadSignatureIsAccepted()
    {
        Assert.Equal(
            AuthenticodeSignature.Kind.AndrewRostad,
            AuthenticodeSignature.Classify(trustOk: true, embeddedSignaturePresent: true, signerSimpleName: "Andrew Rostad"));
    }

    [Theory]
    [InlineData("andrew rostad")]
    [InlineData("Andrew Rostad ")]
    [InlineData("Andrew Rostad LLC")]
    [InlineData("Microsoft Windows")]
    [InlineData(null)]
    public void TrustedSignatureFromAnyoneElseIsOther(string? signer)
    {
        Assert.Equal(
            AuthenticodeSignature.Kind.Other,
            AuthenticodeSignature.Classify(trustOk: true, embeddedSignaturePresent: true, signerSimpleName: signer));
    }

    [Fact]
    public void UntrustedFileWithoutSignatureIsUnsigned()
    {
        Assert.Equal(
            AuthenticodeSignature.Kind.Unsigned,
            AuthenticodeSignature.Classify(trustOk: false, embeddedSignaturePresent: false, signerSimpleName: null));
    }

    [Fact]
    public void UntrustedFileWithEmbeddedSignatureIsOther()
    {
        Assert.Equal(
            AuthenticodeSignature.Kind.Other,
            AuthenticodeSignature.Classify(trustOk: false, embeddedSignaturePresent: true, signerSimpleName: "Andrew Rostad"));
    }

    [Fact]
    public void UnsignedFileOnDiskIsUnsigned()
    {
        var path = typeof(AuthenticodeSignature).Assembly.Location;
        Assert.True(File.Exists(path));
        Assert.False(AuthenticodeSignature.TryReadEmbeddedSigner(path, out _));
        Assert.Equal(AuthenticodeSignature.Kind.Unsigned, AuthenticodeSignature.Classify(path));
    }

    [Fact]
    // notepad.exe is catalog-signed, so it has no embedded signature. dotnet.exe is embedded-signed by CN=.NET.
    public void FileSignedByDotNetIsOther()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        Assert.True(File.Exists(path));
        Assert.True(AuthenticodeSignature.IsTrusted(path));
        Assert.True(AuthenticodeSignature.TryReadEmbeddedSigner(path, out var signer));
        Assert.Equal(".NET", signer);
        Assert.Equal(AuthenticodeSignature.Kind.Other, AuthenticodeSignature.Classify(path));
    }

    [Fact]
    public void SignedReleaseBinariesAreAndrewRostad()
    {
        // CI sets this after signing to the just-signed BatchMuxer.App.exe, installer, and portable exe,
        // separated by ';'. Without it (ordinary test runs) there is no signed BatchMuxer binary to check.
        var list = Environment.GetEnvironmentVariable("BATCHMUXER_SIGNED_FIXTURES");
        if (string.IsNullOrWhiteSpace(list))
        {
            // The post-signing CI step sets this so a missing fixture list fails instead of passing unchecked.
            if (Environment.GetEnvironmentVariable("BATCHMUXER_REQUIRE_SIGNED_FIXTURES") == "1")
            {
                Assert.Fail("BATCHMUXER_SIGNED_FIXTURES is required but was not set.");
            }

            // GitHub Actions sets CI=true. The ordinary Test step runs before signing and excludes this test;
            // any other CI run of it must have the signed fixtures.
            if (Environment.GetEnvironmentVariable("CI") == "true")
            {
                Assert.Fail("BATCHMUXER_SIGNED_FIXTURES is required in CI but was not set.");
            }

            return;
        }

        var paths = list.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.NotEmpty(paths);
        foreach (var path in paths)
        {
            Assert.True(File.Exists(path), path);
            Assert.True(AuthenticodeSignature.TryReadEmbeddedSigner(path, out var signer), path);
            Assert.Equal("Andrew Rostad", signer);
            Assert.Equal(AuthenticodeSignature.Kind.AndrewRostad, AuthenticodeSignature.Classify(path));
        }
    }
}
