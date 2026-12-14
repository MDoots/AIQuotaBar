namespace AIQuotaBar.Providers.GrokBuild.Tests;

using AIQuotaBar.Core.Models;
using AIQuotaBar.Providers.GrokBuild;
using AIQuotaBar.Providers.GrokBuild.Protocol;
using AIQuotaBar.Providers.GrokBuild.Transport;
using Xunit;
using Xunit.Abstractions;

public class GrokBuildUsageProviderTests
{
    private readonly ITestOutputHelper _output;

    public GrokBuildUsageProviderTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private sealed class MockGrokProcessRunner : IGrokProcessRunner
    {
        private readonly Func<IGrokProcessSession, CancellationToken, Task> _handler;

        public MockGrokProcessRunner(Func<IGrokProcessSession, CancellationToken, Task> handler)
        {
            _handler = handler;
        }

        public Task RunAsync(
            string executablePath,
            IReadOnlyList<string> arguments,
            Func<IGrokProcessSession, CancellationToken, Task> sessionAction,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            return _handler(new StubSession(), cancellationToken);
        }

        private sealed class StubSession : IGrokProcessSession
        {
            public Task WriteLineAsync(string line, CancellationToken cancellationToken = default) => Task.CompletedTask;
            public Task<string?> ReadLineAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        }
    }

    private sealed class MockUsageJsonCommandRunner(Func<string>? resultFactory = null, Exception? exception = null)
        : IGrokUsageJsonCommandRunner
    {
        public int CallCount { get; private set; }
        public IReadOnlyList<string>? LastArguments { get; private set; }

        public Task<string> RunAsync(string executablePath, IReadOnlyList<string> arguments, TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastArguments = arguments.ToArray();
            if (exception != null) throw exception;
            return Task.FromResult(resultFactory?.Invoke() ?? string.Empty);
        }
    }

    [Fact]
    public async Task GetUsageAsync_WhenExecutableMissing_ReturnsUnavailable()
    {
        var provider = new GrokBuildUsageProvider(executableLocator: () => null);

        var snapshot = await provider.GetUsageAsync();

        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Equal("Grok Build executable not found on system", snapshot.StatusMessage);
    }

    [Fact]
    public async Task GetUsageAsync_WhenAuthFails_ReturnsUnauthenticated()
    {
        var runner = new MockGrokProcessRunner((_, _) => throw new GrokAuthException("token missing"));
        var provider = new GrokBuildUsageProvider(
            processRunner: runner,
            executableLocator: () => @"C:\bin\grok.exe");

        var snapshot = await provider.GetUsageAsync();

        Assert.Equal(ProviderStatus.Unauthenticated, snapshot.Status);
        Assert.Equal("Grok Build requires sign-in", snapshot.StatusMessage);
    }

    [Fact]
    public async Task GetUsageAsync_WhenTimeoutOccurs_ReturnsTimeout()
    {
        var runner = new MockGrokProcessRunner((_, _) => throw new TimeoutException("timeout"));
        var provider = new GrokBuildUsageProvider(
            processRunner: runner,
            executableLocator: () => @"C:\bin\grok.exe");

        var snapshot = await provider.GetUsageAsync();

        Assert.Equal(ProviderStatus.Timeout, snapshot.Status);
        Assert.Equal("Grok Build did not respond", snapshot.StatusMessage);
    }

    [Fact]
    public async Task GetUsageAsync_WhenRunnerThrowsUnexpectedException_ReturnsErrorSnapshot()
    {
        var runner = new MockGrokProcessRunner((_, _) => throw new InvalidOperationException("Fatal process transport error"));

        var provider = new GrokBuildUsageProvider(
            processRunner: runner,
            executableLocator: () => @"C:\bin\grok.exe");

        var snapshot = await provider.GetUsageAsync();

        Assert.Equal(ProviderStatus.Error, snapshot.Status);
        Assert.Equal("Unable to communicate with Grok Build", snapshot.StatusMessage);
    }

    [Fact]
    public async Task GetUsageAsync_OptedInUsageJson_UsesExactCommandAndSkipsAcpWhenSupported()
    {
        var jsonRunner = new MockUsageJsonCommandRunner(() => File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "grok_proto3_zero.json")));
        var acpCalls = 0;
        var acpRunner = new MockGrokProcessRunner((_, _) =>
        {
            acpCalls++;
            throw new GrokAuthException("test");
        });
        var provider = new GrokBuildUsageProvider(
            processRunner: acpRunner,
            executableLocator: () => @"C:\bin\grok.exe",
            usageJsonCommandRunner: jsonRunner,
            usageJsonCommandEnabled: true);

        var snapshot = await provider.GetUsageAsync();

        Assert.Equal(ProviderStatus.Available, snapshot.Status);
        Assert.Equal(new[] { "usage", "--json" }, jsonRunner.LastArguments);
        Assert.Equal(1, jsonRunner.CallCount);
        Assert.Equal(0, acpCalls);
    }

    [Fact]
    public async Task GetUsageAsync_OptedInUsageJsonFailure_FallsBackToAcpAndStopsRetryingUnsupportedCommand()
    {
        var jsonRunner = new MockUsageJsonCommandRunner(exception: new InvalidOperationException("not supported"));
        var acpCalls = 0;
        var acpRunner = new MockGrokProcessRunner((_, _) =>
        {
            acpCalls++;
            throw new GrokAuthException("test");
        });
        var provider = new GrokBuildUsageProvider(
            processRunner: acpRunner,
            executableLocator: () => @"C:\bin\grok.exe",
            usageJsonCommandRunner: jsonRunner,
            usageJsonCommandEnabled: true);

        var first = await provider.GetUsageAsync();
        var second = await provider.GetUsageAsync();

        Assert.Equal(ProviderStatus.Unauthenticated, first.Status);
        Assert.Equal(ProviderStatus.Unauthenticated, second.Status);
        Assert.Equal(1, jsonRunner.CallCount);
        Assert.Equal(2, acpCalls);
    }

    [Fact]
    public async Task GetUsageAsync_OptedInUsageJsonUnsupportedPayload_FallsBackToAcp()
    {
        var jsonRunner = new MockUsageJsonCommandRunner(() =>
            "{\"subscription_tier\":\"SuperGrok\",\"config\":{\"creditUsagePercent\":12,\"currentPeriod\":{\"type\":\"FUTURE\"}}}");
        var acpCalls = 0;
        var acpRunner = new MockGrokProcessRunner((_, _) =>
        {
            acpCalls++;
            throw new GrokAuthException("test");
        });
        var provider = new GrokBuildUsageProvider(
            processRunner: acpRunner,
            executableLocator: () => @"C:\bin\grok.exe",
            usageJsonCommandRunner: jsonRunner,
            usageJsonCommandEnabled: true);

        var snapshot = await provider.GetUsageAsync();

        Assert.Equal(ProviderStatus.Unauthenticated, snapshot.Status);
        Assert.Equal(1, jsonRunner.CallCount);
        Assert.Equal(1, acpCalls);
    }

    [Fact]
    public async Task GetUsageAsync_UsageJsonDisabledByDefault_UsesOnlyAcp()
    {
        var jsonRunner = new MockUsageJsonCommandRunner(() => "{}");
        var acpRunner = new MockGrokProcessRunner((_, _) => throw new GrokAuthException("test"));
        var provider = new GrokBuildUsageProvider(
            processRunner: acpRunner,
            executableLocator: () => @"C:\bin\grok.exe",
            usageJsonCommandRunner: jsonRunner);

        await provider.GetUsageAsync();

        Assert.Equal(0, jsonRunner.CallCount);
    }

    [Fact]
    public void SelectNonInteractiveAuthMethod_WhenNullInitialize_ReturnsNull()
    {
        var selected = GrokBuildUsageProvider.SelectNonInteractiveAuthMethod(null);
        Assert.Null(selected);
    }

    [Fact]
    public void SelectNonInteractiveAuthMethod_WhenOnlyInteractiveMethods_ReturnsNull()
    {
        var initResult = new GrokInitializeResult
        {
            AuthMethods = new[]
            {
                new GrokAuthMethod { Id = "browser_oauth", Type = "oauth", Interactive = true },
                new GrokAuthMethod { Id = "manual_login", Interactive = true }
            }
        };

        var selected = GrokBuildUsageProvider.SelectNonInteractiveAuthMethod(initResult);

        Assert.Null(selected);
    }

    [Fact]
    public void SelectNonInteractiveAuthMethod_WhenCachedTokenAvailable_SelectsIt()
    {
        var initResult = new GrokInitializeResult
        {
            AuthMethods = new[]
            {
                new GrokAuthMethod { Id = "browser_oauth", Interactive = true },
                new GrokAuthMethod { Id = "cached_token", Interactive = false }
            }
        };

        var selected = GrokBuildUsageProvider.SelectNonInteractiveAuthMethod(initResult);

        Assert.Equal("cached_token", selected);
    }

    [Fact]
    public void SelectNonInteractiveAuthMethod_WhenApiKeyAvailable_SelectsIt()
    {
        var initResult = new GrokInitializeResult
        {
            AuthMethods = new[]
            {
                new GrokAuthMethod { Id = "api_key", Type = "apiKey", Interactive = false }
            }
        };

        var selected = GrokBuildUsageProvider.SelectNonInteractiveAuthMethod(initResult);

        Assert.Equal("api_key", selected);
    }

    [Fact]
    public void SelectNonInteractiveAuthMethod_WhenDefaultIdSpecifiedAndNonInteractive_SelectsDefault()
    {
        var initResult = new GrokInitializeResult
        {
            AuthMethods = new[]
            {
                new GrokAuthMethod { Id = "token", Type = "token", Interactive = false },
                new GrokAuthMethod { Id = "cached_token", Interactive = false }
            },
            Meta = new GrokInitializeMeta { DefaultAuthMethodId = "token" }
        };

        var selected = GrokBuildUsageProvider.SelectNonInteractiveAuthMethod(initResult);

        Assert.Equal("token", selected);
    }

    [Fact]
    public void SelectNonInteractiveAuthMethod_WhenUnknownDefaultSpecified_RejectsUnknownAndSelectsSafeMethod()
    {
        var initResult = new GrokInitializeResult
        {
            AuthMethods = new[]
            {
                new GrokAuthMethod { Id = "cached_token", Interactive = false },
                new GrokAuthMethod { Id = "unknown_custom_interactive_method", Interactive = false }
            },
            Meta = new GrokInitializeMeta { DefaultAuthMethodId = "unknown_custom_interactive_method" }
        };

        var selected = GrokBuildUsageProvider.SelectNonInteractiveAuthMethod(initResult);

        // Unknown default must NOT be chosen; whitelisted cached_token is chosen instead
        Assert.Equal("cached_token", selected);
    }

    [Fact]
    public void SelectNonInteractiveAuthMethod_WhenOnlyUnknownUnmarkedMethods_ReturnsNull()
    {
        var initResult = new GrokInitializeResult
        {
            AuthMethods = new[]
            {
                new GrokAuthMethod { Id = "unknown_web_sso", Type = "unknown_sso", Interactive = false }
            }
        };

        var selected = GrokBuildUsageProvider.SelectNonInteractiveAuthMethod(initResult);

        Assert.Null(selected);
    }

    [Fact]
    public void SelectNonInteractiveAuthMethod_WhenValidLegacyInitializeWithoutAuthMethods_AllowsCachedToken()
    {
        var initResult = new GrokInitializeResult
        {
            ProtocolVersion = 1,
            ServerInfo = new GrokServerInfo { Name = "Grok Build Agent", Version = "0.1.0" },
            AuthMethods = null
        };

        var selected = GrokBuildUsageProvider.SelectNonInteractiveAuthMethod(initResult);

        Assert.Equal("cached_token", selected);
    }

    [Fact]
    public void SelectNonInteractiveAuthMethod_WhenEmptyLegacyInitializeWithoutMetadata_ReturnsNull()
    {
        var initResult = new GrokInitializeResult
        {
            ProtocolVersion = null,
            ServerInfo = null,
            AuthMethods = null
        };

        var selected = GrokBuildUsageProvider.SelectNonInteractiveAuthMethod(initResult);

        Assert.Null(selected);
    }
}
