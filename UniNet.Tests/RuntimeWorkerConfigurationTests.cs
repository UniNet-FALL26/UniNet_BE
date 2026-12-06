using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using UniNet.API;
using UniNet.API.Services;
using Xunit;

namespace UniNet.Tests;

public sealed class RuntimeWorkerConfigurationTests
{
    public static IEnumerable<object?[]> AssessorFlagCombinations()
    {
        foreach (bool? master in new bool?[] { null, false, true })
        foreach (bool? assessor in new bool?[] { null, false, true })
        foreach (var e2e in new[] { false, true })
        foreach (var isolation in new[] { false, true })
            yield return new object?[] { master, assessor, e2e, isolation };
    }

    [Theory]
    [MemberData(nameof(AssessorFlagCombinations))]
    public void AssessorOverrideDoesNotActivateOtherWorkers(bool? master, bool? assessor, bool e2e, bool isolation)
    {
        IConfiguration Config(bool? worker) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["BackgroundWorkers:Enabled"] = master?.ToString(),
            ["AssessorOnboarding:Worker:Enabled"] = worker?.ToString(),
            ["GitHubE2E:DisableUnrelatedWorkers"] = isolation.ToString()
        }.Where(x => x.Value is not null)).Build();
        var services = new ServiceCollection(); services.AddRuntimeWorkers(Config(assessor), e2e);
        var baseline = new ServiceCollection(); baseline.AddRuntimeWorkers(Config(null), e2e);
        var workers = services.Where(x => x.ServiceType == typeof(IHostedService)).ToArray();
        Assert.Equal((assessor ?? master ?? true) && !(e2e && isolation) ? 1 : 0,
            workers.Count(x => x.ImplementationType == typeof(AssessorContractWorker)));
        // Include factory-based session revocation registration in the comparison.
        Assert.Equal(baseline.Where(x => x.ServiceType == typeof(IHostedService) && x.ImplementationType != typeof(AssessorContractWorker)).Select(x => x.ImplementationType),
            workers.Where(x => x.ImplementationType != typeof(AssessorContractWorker)).Select(x => x.ImplementationType));
        Assert.All(workers.Where(x => x.ImplementationType is not null).GroupBy(x => x.ImplementationType), group => Assert.Single(group));
        if (master == false)
            Assert.DoesNotContain(workers, x => x.ImplementationType is not null && x.ImplementationType != typeof(AssessorContractWorker));
    }

    [Fact]
    public void SharedDatabaseInspectionDisablesPersistentWorkersAndRetainsSessionRevocation()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["BackgroundWorkers:Enabled"] = "false",
            ["GitHubSync:Enabled"] = "true" // The registration gate must win even over a stale feature flag.
        }).Build();
        var services = new ServiceCollection().AddLogging().AddSingleton<AccountSessionConnections>();
        services.AddRuntimeWorkers(configuration, isE2E: false);
        using var provider = services.BuildServiceProvider();
        Assert.IsType<AccountSessionConnections>(Assert.Single(provider.GetServices<IHostedService>()));
    }

    [Fact]
    public void MissingMasterFlagPreservesAllExistingWorkerRegistrations()
    {
        var services = new ServiceCollection();
        services.AddRuntimeWorkers(new ConfigurationBuilder().Build(), isE2E: false);
        var workers = services.Where(x => x.ServiceType == typeof(IHostedService)).ToArray();
        Assert.Equal(9, workers.Length);
        Assert.Contains(workers, x => x.ImplementationType == typeof(GitSyncWorker));
        Assert.Contains(workers, x => x.ImplementationType == typeof(NotificationBackgroundWorker));
        Assert.Contains(workers, x => x.ImplementationType == typeof(ChatDeliveryWorker));
        Assert.Contains(workers, x => x.ImplementationType == typeof(ExpiredTokenCleanup));
        Assert.Contains(workers, x => x.ImplementationType == typeof(PortraitCleanup));
        Assert.Single(workers.Where(x => x.ImplementationFactory is not null));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void ExistingE2EIsolationRetainsScopedGitRegistrationOnlyWhenMasterAllowsIt(bool enabled, int expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["BackgroundWorkers:Enabled"] = enabled.ToString(),
            ["GitHubE2E:DisableUnrelatedWorkers"] = "true"
        }).Build();
        var services = new ServiceCollection();
        services.AddRuntimeWorkers(configuration, isE2E: true);
        var workers = services.Where(x => x.ServiceType == typeof(IHostedService)).ToArray();
        Assert.Equal(expected, workers.Length);
        if (enabled) Assert.Equal(typeof(GitSyncWorker), Assert.Single(workers).ImplementationType);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void AdjustmentConsumerRequiresMasterAndNeverRegistersGlobalWorker(bool enabled,int expected)
    {
        var configuration=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        { ["BackgroundWorkers:Enabled"]=enabled.ToString(),["GitHubE2E:DisableUnrelatedWorkers"]="true",
          ["GitHubSync:AdjustmentExecutionEnabled"]="true",["GitHubSync:Enabled"]="false" }).Build();
        var services=new ServiceCollection();services.AddRuntimeWorkers(configuration,true);
        var workers=services.Where(x=>x.ServiceType==typeof(IHostedService)).ToArray();
        Assert.Equal(expected,workers.Length);
        if(enabled)Assert.Equal(typeof(GitContributionAdjustmentWorker),Assert.Single(workers).ImplementationType);
    }
}
