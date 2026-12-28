using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Crawler.Infrastructure.Messaging;

public static class MessagingSetup
{
    public static IServiceCollection AddCrawlerMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        var address = configuration.GetConnectionString("RabbitMq")
            ?? throw new InvalidOperationException("The setting ConnectionStrings:RabbitMq is missing.");

        services.AddSingleton(_ => new RabbitMqConnection(address));
        services.AddSingleton<CrawlRequestPublisher>();
        return services;
    }
}
