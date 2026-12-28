using AwesomeAssertions;
using System.Text.Json;
using Xunit;

namespace mvdmio.TranslationTools.Client.Tests.Unit;

public class ClassLibraryDeclarationEndToEndTests(FirstInitializeFixture firstInitialize)
{
   private const string LIBRARY_ASSEMBLY_NAME = "SourceGeneratorClassLibrary";
   private const string LIBRARY_ORIGIN = LIBRARY_ASSEMBLY_NAME + ":/Strings.resx";

   [Fact]
   public async Task Initialize_OnPublicPath_DeclaresKeysOfClassLibraryWhoseCodeNeverRan()
   {
      var record = await firstInitialize.Record;

      record.AssembliesLoadedBefore.Should().NotContain(LIBRARY_ASSEMBLY_NAME);
      record.OriginsRegisteredBefore.Should().NotContain(LIBRARY_ORIGIN);
      record.DeclarationBodies.Should().ContainSingle();

      using var declaration = JsonDocument.Parse(record.DeclarationBodies.Single());
      var items = declaration.RootElement.GetProperty("items").EnumerateArray().ToArray();

      items.Should().Contain(item =>
         item.GetProperty("origin").GetString() == LIBRARY_ORIGIN
         && item.GetProperty("key").GetString() == "Library.Greeting"
         && item.GetProperty("locale").GetString() == "en"
         && item.GetProperty("value").GetString() == "Hello from the library");

      items.Should().Contain(item =>
         item.GetProperty("origin").GetString() == LIBRARY_ORIGIN
         && item.GetProperty("key").GetString() == "Library.Greeting"
         && item.GetProperty("locale").GetString() == "nl"
         && item.GetProperty("value").GetString() == "Hallo vanuit de bibliotheek");
   }
}
