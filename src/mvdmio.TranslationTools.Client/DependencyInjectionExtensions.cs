using JetBrains.Annotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using mvdmio.TranslationTools.Client.Internal;
using mvdmio.TranslationTools.Client.Placeholders;
using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace mvdmio.TranslationTools.Client;

/// <summary>
/// Service registration helpers for the TranslationTools client.
/// </summary>
[PublicAPI]
public static class DependencyInjectionExtensions
{
   private const string HTTP_CLIENT_NAME = nameof(TranslationToolsClient);

   /// <summary>
   /// Register the TranslationTools client and configure its options.
   /// </summary>
   public static IServiceCollection AddTranslationToolsClient(this IServiceCollection services, Action<TranslationToolsClientOptions> options)
   {
      services.Configure(options);

      services.AddOptions<TranslationToolsClientOptions>()
         .PostConfigure<IOptions<RequestLocalizationOptions>>(static (clientOptions, localizationOptions) =>
            {
               if (clientOptions.SupportedLocales.Length > 0)
                  return;

               clientOptions.SupportedLocales = localizationOptions.Value.SupportedUICultures?.ToArray() ?? localizationOptions.Value.SupportedCultures?.ToArray() ?? [];
            }
         );

      services.AddHttpClient(HTTP_CLIENT_NAME);
      services.AddHttpContextAccessor();
      services.TryAddSingleton<IClientIdStore>(static serviceProvider => FileClientIdStore.For(serviceProvider.GetRequiredService<IOptions<TranslationToolsClientOptions>>().Value));
      services.TryAddSingleton(GlobalPlaceholderRegistry.Empty);
      services.TryAddSingleton<TranslationToolsClient>(static serviceProvider =>
      {
         var httpClientFactory = serviceProvider.GetRequiredService<IHttpClientFactory>();
         var httpClient = httpClientFactory.CreateClient(HTTP_CLIENT_NAME);
         var clientOptions = serviceProvider.GetRequiredService<IOptions<TranslationToolsClientOptions>>();
         var clientIdStore = serviceProvider.GetRequiredService<IClientIdStore>();
         var timeProvider = serviceProvider.GetService<TimeProvider>() ?? TimeProvider.System;
         var logger = serviceProvider.GetService<ILoggerFactory>()?.CreateLogger<TranslationToolsClient>();
         var client = new TranslationToolsClient(httpClient, clientOptions, new LocalTranslationToolsClientCache(), timeProvider, clientIdStore, logger, catalogSource: TranslationCatalog.DiscoverEntries);
         Translations.SetClient(client, clientOptions.Value.DefaultLocale);
         return client;
      });
      services.TryAddSingleton<ITranslationToolsClient>(provider => provider.GetRequiredService<TranslationToolsClient>());
      services.TryAddSingleton<TranslationToolsLiveUpdateService>();

      return services;
   }

   /// <summary>
   /// Register a configuration type whose <see cref="GlobalPlaceholderAttribute"/> instance properties supply
   /// global placeholder values. The type is registered scoped and resolved per request through the ambient
   /// request scope. The declared global names are pushed to the server at startup.
   /// </summary>
   /// <typeparam name="TConfig">A type with <see cref="GlobalPlaceholderAttribute"/> instance properties.</typeparam>
   public static IServiceCollection AddTranslationToolsGlobalPlaceholders<TConfig>(this IServiceCollection services)
      where TConfig : class
   {
      services.TryAddScoped<TConfig>();

      var registry = GlobalPlaceholderRegistry.Build(typeof(TConfig));

      services.RemoveAll<GlobalPlaceholderRegistry>();
      services.AddSingleton(registry);

      return services;
   }

   /// <summary>
   /// Initializes the Translation Tools client: sends the Declaration (every local catalog key with its
   /// Neutral and sibling-locale values; the service stores a value only where it holds none), preloads
   /// supported locales, pushes declared global placeholder names, and starts live updates when
   /// enabled. A client without an API key under <see cref="TranslationToolsClientOptions.AllowMissingApiKey"/>
   /// sends nothing and starts nothing: it logs one warning instead. A failed request is logged as a warning and does not stop the rest of startup: a locale
   /// that fails to preload is fetched by its first lookup, and the heartbeat and live updates start
   /// anyway. Other failures are logged and do not fail application startup. Serves web apps and
   /// Generic Host workers alike.
   /// </summary>
   public static async Task InitializeTranslationToolsClientAsync(this IHost host, CancellationToken cancellationToken = default)
   {
      ConfigurePlaceholderRuntime(host.Services);

      using var scope = host.Services.CreateScope();

      try
      {
         var client = scope.ServiceProvider.GetRequiredService<ITranslationToolsClient>();

         await client.Initialize(cancellationToken);

         if (client is TranslationToolsClient { IsKeyless: true })
         {
            CreateClientLogger(scope.ServiceProvider).LogWarning("TranslationTools client has no API key and AllowMissingApiKey is set. Every lookup answers with the local fallback, and nothing is sent to the service.");
            return;
         }

         await TryPushGlobalsAsync(scope.ServiceProvider, client, cancellationToken);

         var options = scope.ServiceProvider.GetRequiredService<IOptions<TranslationToolsClientOptions>>().Value;
         if (options.EnableLiveUpdates)
         {
            var liveUpdateService = host.Services.GetRequiredService<TranslationToolsLiveUpdateService>();
            var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
            await liveUpdateService.StartAsync(lifetime.ApplicationStopping);
         }
      }
      catch (Exception e)
      {
         var logger = CreateClientLogger(scope.ServiceProvider);
         logger.LogError(e, "Error initializing translation tools client");
      }
   }

   private static void ConfigurePlaceholderRuntime(IServiceProvider rootServices)
   {
      var registry = rootServices.GetService<GlobalPlaceholderRegistry>() ?? GlobalPlaceholderRegistry.Empty;
      var options = rootServices.GetRequiredService<IOptions<TranslationToolsClientOptions>>().Value;
      var loggerFactory = rootServices.GetService<ILoggerFactory>();
      var logger = loggerFactory?.CreateLogger("mvdmio.TranslationTools.Client.Placeholders");

      var httpContextAccessor = rootServices.GetService<IHttpContextAccessor>();
      AmbientScope.SetAccessor(() => httpContextAccessor?.HttpContext?.RequestServices ?? rootServices);

      var resolver = new GlobalPlaceholderResolver(registry);
      PlaceholderRuntime.Configure(resolver, options.ThrowOnPlaceholderError, logger);
   }

   private static ILogger CreateClientLogger(IServiceProvider services)
   {
      return services.GetRequiredService<ILoggerFactory>().CreateLogger<ITranslationToolsClient>();
   }

   private static async Task TryPushGlobalsAsync(IServiceProvider scopedServices, ITranslationToolsClient client, CancellationToken cancellationToken)
   {
      try
      {
         await PushGlobalsAsync(scopedServices, client, cancellationToken);
      }
      catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
      {
         throw;
      }
      catch (Exception exception)
      {
         CreateClientLogger(scopedServices).LogWarning(exception, "TranslationTools global placeholder push failed.");
      }
   }

   private static async Task PushGlobalsAsync(IServiceProvider scopedServices, ITranslationToolsClient client, CancellationToken cancellationToken)
   {
      var registry = scopedServices.GetService<GlobalPlaceholderRegistry>();
      if (registry is null || registry.Names.Count == 0)
         return;

      if (client is not TranslationToolsClient concreteClient)
         return;

      await concreteClient.PushGlobalsAsync(registry.Names.ToArray(), cancellationToken);
   }
}
