using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Xunit;

namespace mvdmio.TranslationTools.Client.Tests.Unit;

[Collection("PlaceholderRuntime")]
public class ClientIdPerKeyAndEnvironmentTests
{
   private const string CLIENT_CATEGORY = "mvdmio.TranslationTools.Client.ITranslationToolsClient";

   [Fact]
   public async Task DefaultStore_KeepsOneClientIdPerApiKeyAndEnvironment()
   {
      var root = Path.Combine(Path.GetTempPath(), "tt-client-id-root-" + Guid.NewGuid().ToString("N"));

      try
      {
         var first = await HeartbeatClientIdAsync(root, "key-one", "dev-a");
         var restarted = await HeartbeatClientIdAsync(root, "key-one", "dev-a");
         var otherKey = await HeartbeatClientIdAsync(root, "key-two", "dev-a");
         var otherEnvironment = await HeartbeatClientIdAsync(root, "key-one", "dev-b");
         var otherCase = await HeartbeatClientIdAsync(root, "key-one", "DEV-A");
         var surroundingSpaces = await HeartbeatClientIdAsync(root, "key-one", " dev-a ");
         var publicConstructor = await HeartbeatClientIdFromPublicConstructorAsync(root, "key-one", "dev-a");

         restarted.Should().Be(first);
         otherCase.Should().Be(first);
         surroundingSpaces.Should().Be(first);
         publicConstructor.Should().Be(first);
         new[] { first, otherKey, otherEnvironment }.Distinct().Should().HaveCount(3);
      }
      finally
      {
         if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
      }
   }

   [Fact]
   public async Task DefaultStore_WithNullApiKeyAndTheOptionOff_LogsApiKeyIsRequired_AndSendsNothing()
   {
      var root = Path.Combine(Path.GetTempPath(), "tt-client-id-root-" + Guid.NewGuid().ToString("N"));
      var handler = new HeartbeatHandler();
      var logs = new CategoryLoggerProvider();

      try
      {
         using var host = BuildHost(handler, root, null, "dev-a", logs);
         await host.InitializeTranslationToolsClientAsync(TestContext.Current.CancellationToken);

         var error = logs.Entries.Where(entry => entry.Category == CLIENT_CATEGORY).Should().ContainSingle().Subject;
         error.Message.Should().Be("Error initializing translation tools client");
         error.Exception.Should().BeOfType<ArgumentException>().Which.Message.Should().Be("ApiKey is required. (Parameter 'options')");
         handler.RequestCount.Should().Be(0);
      }
      finally
      {
         if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
      }
   }

   private static async Task<Guid> HeartbeatClientIdAsync(string root, string apiKey, string environment)
   {
      var handler = new HeartbeatHandler();

      using var host = BuildHost(handler, root, apiKey, environment, new CategoryLoggerProvider());
      await host.InitializeTranslationToolsClientAsync(TestContext.Current.CancellationToken);
      await handler.HeartbeatSeen.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

      return handler.ClientId;
   }

   private static async Task<Guid> HeartbeatClientIdFromPublicConstructorAsync(string root, string apiKey, string environment)
   {
      var handler = new HeartbeatHandler();
      var options = new TranslationToolsClientOptions
      {
         ApiKey = apiKey,
         Environment = environment,
         ClientIdRootOverride = root,
         SupportedLocales = [new CultureInfo("en")]
      };

      using var client = new TranslationToolsClient(new HttpClient(handler), Options.Create(options));
      await client.Initialize(TestContext.Current.CancellationToken);
      await handler.HeartbeatSeen.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

      return handler.ClientId;
   }

   private static IHost BuildHost(HeartbeatHandler handler, string root, string? apiKey, string environment, CategoryLoggerProvider logs)
   {
      var builder = Host.CreateApplicationBuilder();
      builder.Logging.ClearProviders();
      builder.Logging.AddProvider(logs);
      builder.Services.AddSingleton<TimeProvider>(new FakeTimeProvider());
      builder.Services.AddTranslationToolsClient(options =>
      {
         options.ApiKey = apiKey!;
         options.Environment = environment;
         options.ClientIdRootOverride = root;
         options.SupportedLocales = [new CultureInfo("en")];
      });
      builder.Services.AddHttpClient(nameof(TranslationToolsClient)).ConfigurePrimaryHttpMessageHandler(() => handler);

      return builder.Build();
   }

   private sealed class HeartbeatHandler : HttpMessageHandler
   {
      private readonly TaskCompletionSource _heartbeatSeen = new(TaskCreationOptions.RunContinuationsAsynchronously);
      private int _requestCount;

      public Task HeartbeatSeen => _heartbeatSeen.Task;

      public int RequestCount => _requestCount;

      public Guid ClientId { get; private set; }

      protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
      {
         Interlocked.Increment(ref _requestCount);

         if (request.RequestUri!.AbsolutePath.EndsWith("/heartbeat", StringComparison.Ordinal))
         {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            ClientId = JsonDocument.Parse(body).RootElement.GetProperty("clientId").GetGuid();
            _heartbeatSeen.TrySetResult();
         }

         return new HttpResponseMessage(HttpStatusCode.OK)
         {
            Content = new StringContent("[]", System.Text.Encoding.UTF8, "application/json")
         };
      }
   }
}
