using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace ShopLedger.Infrastructure.Telemetry;

/// <summary>
/// One place that decides what a trace is called and where it goes. Both hosts call this with
/// their own service name, and both export to the same OTLP endpoint, which is what lets a
/// request that ends in a background job appear as a single trace across two processes.
/// </summary>
public static class Telemetry
{
    public const string SourceName = "ShopLedger";

    public static readonly ActivitySource Source = new(SourceName);

    public static IServiceCollection AddShopLedgerTelemetry(
        this IServiceCollection services,
        IConfiguration configuration,
        string serviceName)
    {
        var endpoint = configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing =>
            {
                tracing.AddSource(SourceName);
                tracing.AddHttpClientInstrumentation();

                if (!string.IsNullOrWhiteSpace(endpoint))
                {
                    tracing.AddOtlpExporter(options => options.Endpoint = new Uri(endpoint));
                }
            });

        return services;
    }
}
