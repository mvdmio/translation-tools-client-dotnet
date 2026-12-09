# mvdmio.TranslationTools.Client

Use `mvdmio.TranslationTools.Client` in a .NET application to load translations from TranslationTools while keeping local `.resx` files available as a fallback.

## Install

```bash
dotnet add package mvdmio.TranslationTools.Client
```

Targets `net10.0` and `net11.0`. Apps on .NET 8 or 9 stay on 3.x.

## What you get

- DI registration for the TranslationTools client
- runtime translation lookups through `ITranslationToolsClient`
- generated strongly typed localization classes from neutral `.resx` files
- `{token}` placeholder substitution, including ambient global placeholders
- Plural values that render in the form for a number
- optional live updates for runtime translations
- optional environment scoping and presence heartbeat
- fallback to local `.resx` resources
- initialize sends a Declaration of every local key, then preloads the Effective locale of each supported locale

## Configure

Register the client during startup:

```csharp
using mvdmio.TranslationTools.Client;

builder.Services.AddTranslationToolsClient(options => {
   options.ApiKey = "project-api-key";
   options.DefaultLocale = "en";
   options.EnableLiveUpdates = true;
});

var app = builder.Build();
await app.InitializeTranslationToolsClientAsync();
```

`InitializeTranslationToolsClientAsync` first sends the Declaration: every local catalog key under your Environment, including the keys of `.resx` files in class libraries the application depends on (even when no code in them has run yet), with its Neutral value as `DefaultLocale` and every sibling-locale `.resx` value. The service adds those keys to the Environment and removes none. It stores a value only where it holds none for that key and locale, so a start never overwrites a value stored on the service, and edits made in TranslationTools stay. Changed text for an existing key reaches the service through `translations push`, or as a new key. Then the client preloads the Effective locale of each of `SupportedLocales` (or of the culture the app started under when it names none), so the cache holds the service's values. A failed Declaration is logged and does not fail application startup. A failed locale preload or globals push is logged as a warning too, and the heartbeat and live updates start anyway; a locale that failed to preload is fetched by the first lookup that needs it.

### Options

| Option | Type | Default | Description |
| --- | --- | --- | --- |
| `ApiKey` | `string` | _(required)_ | Your TranslationTools project API key, sent as the `Authorization` header. A blank key is allowed only with `AllowMissingApiKey`; otherwise the client refuses to build. |
| `AllowMissingApiKey` | `bool` | `false` | Run without an API key: with a blank `ApiKey`, every lookup answers with the local fallback and nothing is sent to the service. A present key wins. See [Running without an API key](#running-without-an-api-key). |
| `DefaultLocale` | `string` | `"en"` | Substituted for a lookup's locale whenever that locale's name is blank (the invariant culture) before the lookup consults the cache or calls the service, so that background jobs and other invariant-culture callers resolve to a real locale instead of a collapsed request path. Must be blank-free and recognised by the runtime; validated when the client is constructed. |
| `SupportedLocales` | `CultureInfo[]` | `[]` | Locales preloaded during initialization. When left empty, the app's `RequestLocalizationOptions` cultures are used. When the app names none and has no request localization, the client preloads the Effective locale of the culture the app started under, which is `DefaultLocale` for the invariant culture. An entry with no name (the invariant culture) preloads `DefaultLocale`, and a locale that resolves to the same name as an earlier entry is fetched once. |
| `EnableLiveUpdates` | `bool` | `false` | Enables built-in WebSocket live translation updates. See [Live updates](#live-updates). |
| `Environment` | `string?` | `null` | Deployment environment name used to scope fetched translations. Blank or whitespace means the unnamed Environment. A set name may use letters, digits, `.`, `_`, or `-` only, must be at most 64 characters after trim, and must not be `.` or `..`. Validated when the client is constructed. See [Environment scoping](#environment-scoping). |
| `EnableHeartbeat` | `bool` | `true` | Periodically reports client presence to the server. See [Heartbeat and client identity](#heartbeat-and-client-identity). |
| `HeartbeatInterval` | `TimeSpan` | `1 hour` | Interval between heartbeat reports. |
| `ThrowOnPlaceholderError` | `bool` | `false` | Throw `PlaceholderSubstitutionException` on an unresolved placeholder instead of degrading. See [Placeholders](#placeholders). |
| `ThrowOnLookupError` | `bool` | `false` | Let a failed single-key lookup throw instead of degrading to the local fallback. See [Local fallback](#local-fallback). |
| `LookupTimeout` | `TimeSpan` | `5 seconds` | Upper bound on how long a single-key lookup waits for the service before it degrades (or throws, with `ThrowOnLookupError`). Does not bound a whole-locale lookup, and never changes the `HttpClient`'s own timeout. |

### Workers and console apps

A worker on the .NET Generic Host initializes the client the same way a web app does, and gets the Declaration, the Preload, the global placeholder push, the heartbeat, and live updates when enabled. Live updates stop when the host stops.

```csharp
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddTranslationToolsClient(options => options.ApiKey = "project-api-key");

using var host = builder.Build();
await host.InitializeTranslationToolsClientAsync();
```

A worker usually runs under the invariant culture and names no `SupportedLocales`. The client then preloads `DefaultLocale`, so a job that reads many translations makes one request instead of one per key.

A console app with no host resolves `ITranslationToolsClient` from its service provider and calls `Initialize`. That sends the Declaration and runs the Preload, but skips the global placeholder push and live updates.

```csharp
var services = new ServiceCollection();
services.AddTranslationToolsClient(options => options.ApiKey = "project-api-key");

using var provider = services.BuildServiceProvider();
var client = provider.GetRequiredService<ITranslationToolsClient>();
await client.Initialize();
```

## Use the client

```csharp
using System.Globalization;
using mvdmio.TranslationTools.Client;

var client = app.Services.GetRequiredService<ITranslationToolsClient>();

var item = await client.GetAsync(Localizations.Keys.Button_Save, new CultureInfo("en"));
var locale = await client.GetLocaleAsync(new CultureInfo("en"));
```

Translation keys match without regard to case within an origin, as the service matches them. A lookup for `Action.Edit` is answered by a cached `action.edit`, so a key the service stores in another casing hits the cache. The `TranslationItemResponse` that comes back holds the key in the casing the service stores, so that lookup returns `Key = "action.edit"`. The source generator matches locale `.resx` keys to neutral `.resx` keys without regard to case too: a Dutch `action.edit` feeds the generated local fallback and the catalog entry of the neutral `Action.Edit`, and both use the neutral file's casing.

## Runtime keys

An app that creates keys while it runs, such as a record whose name is a translated text, declares, writes, and reads them through `ITranslationToolsClient`. The key lives under any Origin you choose, for example `MyApp.staging:/WorkProcessTemplates.resx`, and never enters the catalog.

```csharp
using System.Globalization;
using mvdmio.TranslationTools.Client;

var client = app.Services.GetRequiredService<ITranslationToolsClient>();
var name = new TranslationRef("MyApp.staging:/WorkProcessTemplates.resx", "WorkProcessTemplate.3f2a0c1e.Name");

// Declare: add the key to the Environment, with a starting text.
await client.DeclareAsync([new TranslationCatalogKey(name.Origin, name.Key, "Intake")]);

// Write: store the text people edited.
await client.WriteAsync([new TranslationValueWrite(name, new CultureInfo("nl"), "Intake NL")]);

// Read: the text the service stores, or null when it stores nothing.
string? stored = await client.GetStoredValueAsync(name, new CultureInfo("nl"));
```

- `DeclareAsync` never overwrites a stored value and renews the key's 7-day expiry, so call it on every start for the keys that still exist. It throws when the request fails.
- `WriteAsync` overwrites each value that differs, keeps the previous text in the key's history, queues Auto-translation, and opens Review requests. The client's own cache answers the written text at once. A null value is rejected before any request; an empty string clears the text. It throws when the request fails, and the cache stays as it was.
- `GetStoredValueAsync` answers null for nothing stored (no row, or a null, empty, or whitespace value) and the stored text otherwise, untrimmed. It always asks the service, never reads or writes the cache, and ignores the local fallback. It always throws when the service cannot answer, whatever `ThrowOnLookupError` says: an `HttpRequestException` for a failing status or a transport failure, a `TranslationLookupException` when `LookupTimeout` passes, and an `OperationCanceledException` for a cancelled token. A failed read must never look like an empty field.
- `GetAsync` is unchanged: it answers from the cache, never throws, and degrades to the local fallback.

The startup Declaration and the keys from your `.resx` files work as before.

## Environment scoping

Set `Environment` to scope the translations this deployment fetches to a named environment, for example `production` or `staging`:

```csharp
builder.Services.AddTranslationToolsClient(options => {
   options.ApiKey = "project-api-key";
   options.DefaultLocale = "en";
   options.Environment = "production";
});
```

When `Environment` is set (non-blank):

- it is appended as the final path segment on translation fetch requests, so the server returns only the keys that belong to this environment;
- it is included in the periodic heartbeat, so the server can track which environment each client reports from.

A set name may use letters, digits, `.`, `_`, or `-` only, must be at most 64 characters after trim, and must not be `.` or `..`. The client rejects an illegal name when it is constructed. The value is sent trimmed and as-is; the server lowercases it, so `Production` and `production` resolve to the same environment. When `Environment` is left unset (or blank/whitespace), the client fetches translations from the unnamed environment.

Use the same environment name here that `mvdmio.TranslationTools.Tool` pushes keys into (the `environment` setting in `.mvdmio-translations.yml`), so the keys your deployment requests match the keys that were declared.

## Use generated localizations

Add a neutral `.resx` file to your project, for example `Localizations.resx`:

```xml
<?xml version="1.0" encoding="utf-8"?>
<root>
  <data name="Button.Save">
    <value>Save</value>
  </data>
  <data name="Button.Cancel">
    <value>Cancel</value>
  </data>
</root>
```

Then use the generated members in code:

```csharp
using System.Globalization;

var text = Localizations.Button_Save;
var key = Localizations.Keys.Button_Save;
var asyncText = await Localizations.GetAsync("Button.Save");
var dutch = await Localizations.GetAsync("Button.Save", new CultureInfo("nl-NL"));
```

## Placeholders

Translation values can contain `{token}` placeholders that are filled in at render time. A token name starts with a lowercase letter and continues with letters or digits (`[a-z][a-zA-Z0-9]*`). To render a literal brace, wrap it in apostrophes (`'{'`, `'}'`); a doubled apostrophe (`''`) renders a literal apostrophe.

There are two kinds of placeholders:

- **key-scoped tokens** — supplied per call; each becomes a required parameter on the generated accessor;
- **global placeholders** — declared once and resolved ambiently on every render.

### Key-scoped tokens

When a neutral `.resx` value contains tokens that are not declared globals, the source generator turns that member into a method with one `string` parameter per token, in first-seen order:

```xml
<data name="Greeting">
  <value>Hello {firstName}, you have {messageCount} new messages.</value>
</data>
```

```csharp
var text = Localizations.Greeting(firstName: "Ada", messageCount: "3");
// -> "Hello Ada, you have 3 new messages."
```

A token whose name is a C# keyword is escaped with `@` in the parameter list (a `{class}` token becomes a `@class` parameter). If two distinct tokens in one value would produce the same parameter name, the generator reports a build diagnostic instead of emitting an ambiguous method.

### Global placeholders

Globals are values that apply across many translations — the signed-in user, the application name, the current tenant — that you do not want to pass on every call. Declare them as properties on a configuration type and mark each with `[GlobalPlaceholder]`:

```csharp
using mvdmio.TranslationTools.Client;

public sealed class TranslationGlobals
{
   private readonly IHttpContextAccessor _httpContextAccessor;

   public TranslationGlobals(IHttpContextAccessor httpContextAccessor)
   {
      _httpContextAccessor = httpContextAccessor;
   }

   // Token name defaults to the camelCased property name: {userName}.
   [GlobalPlaceholder]
   public string UserName => _httpContextAccessor.HttpContext?.User.Identity?.Name ?? "";

   // Override the token name explicitly: {appName}.
   [GlobalPlaceholder("appName")]
   public string ApplicationName => "Contoso";
}
```

Register the type during startup:

```csharp
builder.Services.AddTranslationToolsGlobalPlaceholders<TranslationGlobals>();
```

The type is registered as a scoped service and resolved per request through the ambient request scope (`HttpContext.RequestServices`), so globals can read request-specific state such as the current user. The declared global names are pushed to the server when the client initializes. Tokens that match a declared global are filled automatically and do **not** appear as generated method parameters.

Non-string global values (for example `int`, `decimal`, `DateTime`) are formatted with the invariant culture so they render identically across requests and platforms.

### Resolution order

For each token in a value, the client resolves in this order:

1. a per-call binding (a generated method parameter, or `SetPlaceholder(...)`) — a binding shadows a global of the same name;
2. a registered global, resolved from the current request scope;
3. otherwise the token is unresolved (see [Error handling](#error-handling)).

### Dynamic keys

For keys looked up by string at runtime rather than through a generated member, use the fluent builder:

```csharp
using System.Globalization;

var text = Translations.WithPlaceholders(Localizations.Keys.Greeting)
   .SetPlaceholder("firstName", "Ada")
   .SetPlaceholder("messageCount", "3")
   .ForLocale(new CultureInfo("nl-NL")) // optional; defaults to CurrentUICulture
   .Render();                           // or await RenderAsync()
```

On this path the client cannot know which tokens are key-scoped, so any token that is neither bound nor a registered global is treated as unresolved.

### Error handling

By default an unresolved placeholder degrades gracefully: the raw `{token}` is left in the string and a warning is logged. A token is unresolved when no value is supplied for a key-scoped token, or when a global cannot be resolved (used outside a request scope, the property getter threw, or the value was null). Supplying a binding for a token that does not appear in the value also logs a warning.

Set `ThrowOnPlaceholderError = true` to throw `PlaceholderSubstitutionException` on any of these cases instead:

```csharp
builder.Services.AddTranslationToolsClient(options => {
   options.ApiKey = "project-api-key";
   options.ThrowOnPlaceholderError = true;
});
```

A value fetched at runtime (for example after a [live update](#live-updates)) may contain a token that did not exist in the neutral `.resx` at build time. Through a generated accessor such an unknown token is left untouched as a literal `{token}` without warning, so server-side edits never break a render.

## Plurals

A Plural is a value that is one ICU plural argument wrapping the whole value, with nothing before or after it:

```
{count, plural, =0 {Your cart is empty} one {# item in {cartName}} other {# items in {cartName}}}
```

The argument name (`count`) starts with a lowercase letter and continues with letters or digits. Each case is a selector followed by a form in braces. The selectors are `=N` (an exact number), `zero`, `one`, `two`, `few`, `many`, and `other`; a selector appears once per value, and at least one case is required. `offset:`, `select`, `selectordinal`, a second plural, and a plural nested in a form are not supported.

The client picks the form for the number you pass. An exact case (`=0`) wins over the CLDR cardinal category of the number in the locale being rendered; a missing category falls back to `other`. Inside a form, `#` and the argument token (`{count}`) print the number with the locale's digit grouping (`1,000` in `en`, `1.000` in `nl`); an app that runs with `InvariantGlobalization` prints the invariant grouping. A negative number picks its form by its absolute value. Inside a form, `{cartName}` tokens and the apostrophe rules of [Placeholders](#placeholders) apply, and `'#'` prints a literal `#`.

### Generated accessors

A key whose Neutral value is a Plural always becomes a method. Its first parameter is the number, a `long` named after the argument, followed by one `string` parameter for each token in any form, in first-seen order. Declared global placeholders and the argument itself are not parameters, and words that are part of the ICU syntax (`file` in `one {file} other {files}`) are not tokens:

```xml
<data name="Cart.ItemCount">
  <value>{count, plural, =0 {Your cart is empty} one {# item in {cartName}} other {# items in {cartName}}}</value>
</data>
```

```csharp
var text = Localizations.Cart_ItemCount(count: 5, cartName: "Groceries");
// -> "5 items in Groceries"
```

Each locale holds its own Plural, with the forms its language needs. The Polish value of the same key has `few` and `many` cases.

### Dynamic keys

For a key looked up by string, pass the number to the fluent builder:

```csharp
var text = Translations.WithPlaceholders(Localizations.Keys.Cart_ItemCount)
   .SetPlaceholder("cartName", "Groceries")
   .SetPluralNumber(5)
   .Render();
```

### Missing number and non-Plural values

When a Plural is rendered without a number, the client logs the warning "No number supplied for the Plural in this value." and renders the `other` form with `#` left as it is. With `ThrowOnPlaceholderError = true` it throws `PlaceholderSubstitutionException` with that message instead. A number passed for a value that is not a Plural is ignored.

### What is not a Plural

A value that does not follow the shape above renders as plain text with ordinary placeholder substitution: a plural fragment inside other text (`You have {count, plural, one {# item} other {# items}} left`), a value with several plurals, and a plural nested in another plural's form.

Put a Plural on a new key. An app build that runs an older client shows the raw ICU text of a Plural value.

## Per-locale seeding from sibling `.resx` files

When the source generator finds locale-specific sibling files next to a neutral `.resx` (for example `Localizations.resx`, `Localizations.nl.resx`, `Localizations.de.resx`), it embeds the per-locale values in the generated class.

When generated members hit the API for a key the server does not yet have, the client sends every known locale value via the `localeValues` query parameter. The server seeds any missing locale rows from those values, so all locales become populated on first access instead of only the requested locale.

Existing non-empty translations on the server are never overwritten by this seeding path.

## Local fallback

A single-key lookup — through a generated localization accessor, `ITranslationToolsClient.GetAsync`, or the fluent builder — never throws. If the service cannot answer (a missing key, an unreachable service, a server error, a timeout, or a rejected API key), the lookup degrades instead: it is logged, and answered from the `.resx` text your project shipped with rather than failing the caller.

Before a lookup runs, its locale is resolved to the **effective locale**: a blank locale name (the invariant culture, which is what a scheduled job commonly runs under) is replaced with `DefaultLocale`; any other locale is used as named. The effective locale is what the fallback chain below is matched against.

For a generated accessor, which always supplies the neutral `.resx` value and the per-locale `.resx` dictionary the source generator embeds, the chain is, in order:

1. the value the service returned;
2. the `.resx` entry for the effective locale, matched on its exact name (`nl-NL` does not match an entry stored under `nl`);
3. the neutral `.resx` value;
4. the translation key itself, so the result is never null or empty.

`{token}` placeholders in a fallback value are still substituted. Calling `ITranslationToolsClient` directly with no local text to fall back on returns a response whose value is `null` instead of throwing.

Two safeguards keep a degraded service from turning into a slow one instead of a failing one:

- **Timeout.** A single-key lookup gives up after `LookupTimeout` (5 seconds by default) and degrades, rather than waiting indefinitely.
- **Suppression.** A failure that says the service itself is unreachable or broken — a connection failure, a timeout, or a `5xx` — suppresses further single-key lookups for one minute; every lookup in that window is answered from local fallback without calling the service. A response the service produced about one request, such as a `401` or a `404`, does not open this window. Nothing probes the service in the background: the first lookup after the window passes is a live call, which either succeeds or reopens the window.

A local fallback is never written to the cache, so the next lookup for that key retries the service rather than repeating stale local text. A rejected API key (`401`) is logged at `Error`; every other degraded lookup is logged at `Warning`, naming the translation key and the effective locale and distinguishing "the service could not answer" from "the service has no value for this key".

A whole-locale lookup (`ITranslationToolsClient.GetLocaleAsync`) is not covered by this fallback: it still throws if the service cannot answer, since there is no per-key neutral value to fall back to.

Set `ThrowOnLookupError = true` to restore the previous behavior and let a single-key lookup throw instead of degrading:

```csharp
builder.Services.AddTranslationToolsClient(options => {
   options.ApiKey = "project-api-key";
   options.ThrowOnLookupError = true;
});
```

The exception is the one the fetch produced, so the types you caught before this contract existed still apply: `HttpRequestException` for an unsuccessful response or a connection failure, `JsonException` for a body the client cannot read. A timeout and a suppressed lookup have no such exception of their own and throw `TranslationLookupException`.

A cancellation your own code requested is never treated as a failure; it always propagates as a cancellation, regardless of `ThrowOnLookupError`.

### Running without an API key

A throwaway deployment, such as a test bed or a developer machine without the secret store, has no use for a key. Set `AllowMissingApiKey = true` and leave `ApiKey` blank, and the client runs in keyless mode:

```csharp
builder.Services.AddTranslationToolsClient(options => {
   options.ApiKey = "";
   options.AllowMissingApiKey = true;
});
```

- Every single-key lookup answers with the local fallback for the asked locale, or the neutral value when the app ships none for that locale, and nothing is ever sent to the service. A key with no local fallback answers as a failed lookup does: a null value from `ITranslationToolsClient.GetAsync`, the key's name from `Translations.Get` and the generated accessors. `ThrowOnLookupError` does not apply, because nothing failed.
- `InitializeTranslationToolsClientAsync` sends no Declaration, preloads nothing, pushes no global placeholders, and starts neither the heartbeat nor live updates. It logs one warning each time it runs, and no warning per lookup.
- `WriteAsync`, `DeclareAsync`, `GetStoredValueAsync`, and `GetLocaleAsync` throw `InvalidOperationException` at once, before any request, because they need the service.

The option changes nothing when `ApiKey` holds a key. A blank key without the option fails: startup logs `ApiKey is required.`, and generated accessors throw `Translations is not initialized`.

## Live updates

Set `EnableLiveUpdates = true` if you want runtime translations to refresh automatically while the app is running.

## Heartbeat and client identity

When `EnableHeartbeat` is `true` (the default), the client periodically reports its presence to the server so deployments can be tracked. The first heartbeat is sent during initialization and then repeats every `HeartbeatInterval` (one hour by default). Each report carries a stable client id, the configured `Environment`, the platform, and the client version.

Heartbeats are best-effort: a failed report is logged and retried on the next tick, and never surfaces as an exception in your application.

The client id is a GUID kept per API key and `Environment` name, so two applications that differ in either one register as two Clients. The `Environment` name is compared without regard to letter case and surrounding spaces. The id is persisted to `{LocalApplicationData}/mvdmio/TranslationTools/<hash>/client-id`, where `<hash>` is a SHA-256 hash of the API key and the Environment name, so the API key is never written to disk. An application keeps its id across restarts, and a changed API key or Environment name gives a new id. If that file cannot be read or written, a fresh in-memory id is used instead. The client never reads, changes, or deletes `{LocalApplicationData}/mvdmio/TranslationTools/client-id`, the single file earlier client versions share. To control where the id is stored, register your own `IClientIdStore` before calling `AddTranslationToolsClient`.

Opt out of heartbeat and client tracking entirely with `EnableHeartbeat = false`, or change the cadence with `HeartbeatInterval`:

```csharp
builder.Services.AddTranslationToolsClient(options => {
   options.ApiKey = "project-api-key";
   options.EnableHeartbeat = false;        // disable presence reporting
   options.HeartbeatInterval = TimeSpan.FromMinutes(15); // or tune the cadence
});
```
