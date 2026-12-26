using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BuildingBlocks;

/// <summary>Healthy when a Kafka broker answers.</summary>
public sealed class KafkaHealthCheck(IAdminClient adminClient) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        // The Kafka client takes a timeout here, not a CancellationToken.
        await adminClient.DescribeClusterAsync(
            new DescribeClusterOptions { RequestTimeout = TimeSpan.FromSeconds(3) });
        return HealthCheckResult.Healthy();
    }
}
