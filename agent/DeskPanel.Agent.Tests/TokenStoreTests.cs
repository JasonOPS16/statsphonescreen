using DeskPanel.Agent.Config;

namespace DeskPanel.Agent.Tests;

public class TokenStoreTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "deskpanel-tests", Guid.NewGuid().ToString("n"));

    private string ConfigPath => Path.Combine(_directory, "config.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Generates_256_bits_of_randomness()
    {
        string token = TokenStore.Generate();

        // base64url of 32 bytes, unpadded.
        Assert.Equal(43, token.Length);
        Assert.DoesNotContain('=', token);
        Assert.DoesNotContain('+', token);
        Assert.DoesNotContain('/', token);
    }

    [Fact]
    public void Generates_a_different_token_every_time()
    {
        var tokens = new HashSet<string>();
        for (int i = 0; i < 100; i++)
        {
            Assert.True(tokens.Add(TokenStore.Generate()), "generated a duplicate token");
        }
    }

    [Fact]
    public void Round_trips_the_token_through_the_encrypted_config()
    {
        var store = new TokenStore(ConfigPath);

        string created = store.LoadOrCreate();
        string reloaded = new TokenStore(ConfigPath).LoadOrCreate();

        Assert.Equal(created, reloaded);
    }

    [Fact]
    public void Never_writes_the_token_in_the_clear()
    {
        var store = new TokenStore(ConfigPath);
        string token = store.LoadOrCreate();

        string onDisk = File.ReadAllText(ConfigPath);

        Assert.DoesNotContain(token, onDisk, StringComparison.Ordinal);
    }

    [Fact]
    public void Reset_replaces_the_token()
    {
        var store = new TokenStore(ConfigPath);
        string first = store.LoadOrCreate();

        string second = store.Reset();

        Assert.NotEqual(first, second);
        Assert.Equal(second, new TokenStore(ConfigPath).LoadOrCreate());
    }

    [Fact]
    public void Replaces_a_corrupt_config_rather_than_failing()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(ConfigPath, "{ not json at all");

        string token = new TokenStore(ConfigPath).LoadOrCreate();

        Assert.Equal(43, token.Length);
    }

    [Fact]
    public void ToString_does_not_leak_the_token()
    {
        var store = new TokenStore(ConfigPath);
        string token = store.LoadOrCreate();

        Assert.DoesNotContain(token, store.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("abc", "abc", true)]
    [InlineData("abc", "abd", false)]
    [InlineData("abc", "ab", false)]
    [InlineData("abc", "abcd", false)]
    [InlineData("abc", "", false)]
    [InlineData("abc", null, false)]
    public void Matches_compares_exactly(string expected, string? presented, bool shouldMatch)
    {
        Assert.Equal(shouldMatch, TokenStore.Matches(expected, presented));
    }
}
