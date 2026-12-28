using Microsoft.Extensions.Options;
using System.Net;
using Xunit;

namespace mvdmio.TranslationTools.Client.Tests.Unit;

public sealed class FirstInitializeFixture : IAsyncLifetime
{
   public Task<FirstInitializeRecord> Record { get; } = InitializeClientAsync();

   public async ValueTask InitializeAsync()
   {
      await Task.WhenAny(Record);
   }

   public ValueTask DisposeAsync()
   {
      return ValueTask.CompletedTask;
   }

   private static async Task<FirstInitializeRecord> InitializeClientAsync()
   {
      var assembliesLoadedBefore = AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetName().Name).ToArray();
      var originsRegisteredBefore = TranslationCatalog.Entries.Select(entry => entry.Origin).ToArray();

      var handler = new RecordingHandler();
      using var client = new TranslationToolsClient(
         new HttpClient(handler),
         Options.Create(
            new TranslationToolsClientOptions
            {
               ApiKey = "api-key",
               DefaultLocale = "en",
               EnableHeartbeat = false
            }
         )
      );

      await client.Initialize(TestContext.Current.CancellationToken);

      return new FirstInitializeRecord(assembliesLoadedBefore, originsRegisteredBefore, handler.DeclarationBodies);
   }

   private sealed class RecordingHandler : HttpMessageHandler
   {
      public List<string> DeclarationBodies { get; } = [];

      protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
      {
         var path = request.RequestUri?.AbsolutePath ?? string.Empty;

         if (request.Method == HttpMethod.Post && path.EndsWith("/api/v1/translations/declaration", StringComparison.Ordinal))
         {
            DeclarationBodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK);
         }

         return new HttpResponseMessage(HttpStatusCode.OK)
         {
            Content = new StringContent("[]")
         };
      }
   }
}

public sealed record FirstInitializeRecord(
   IReadOnlyList<string?> AssembliesLoadedBefore,
   IReadOnlyList<string> OriginsRegisteredBefore,
   IReadOnlyList<string> DeclarationBodies
);
