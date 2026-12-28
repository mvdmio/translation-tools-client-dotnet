# Changelog

## 2026-12-28: The CLI uses YamlDotNet 18.1.2

`mvdmio.TranslationTools.Tool` now depends on YamlDotNet 18.1.2 instead of 16.3.0, which has a known high-severity vulnerability (CVE-2026-142212): a small YAML document can crash a program that loads it with `YamlStream.Load`. The tool never makes that call, so `.mvdmio-translations.yml` could not trigger the crash. The file format stays the same. A file with broken YAML still stops the command with the line and column, and that error now ends with a stack trace. Update the tool to 4.2.2 for it.

## 2026-12-08: The client keeps one Client id per API key and Environment

The default Client id is no longer one file for the whole user account. The client keeps one id per API key and Environment name, in a folder under `{LocalApplicationData}/mvdmio/TranslationTools` named by a SHA-256 hash of the two, so the API key is never written to disk. Two applications of two Projects on one machine no longer collide on the service's `409`, and two applications that share one API key and use different Environment names each count as a Client of their own Environment. An Environment name that differs only in letter case or surrounding spaces counts as the same Environment. An application keeps its id across restarts, a changed API key gives a new id, and an `IClientIdStore` you register still replaces the default. Every application registers one new Client the first time it runs after the upgrade. The old shared `client-id` file is not read, changed, or deleted, so applications on older client versions keep using it. Depend on 4.2.1 for it.

## 2026-11-18: A client can run without an API key

`TranslationToolsClientOptions` gains `AllowMissingApiKey` (default `false`). With it set and a blank `ApiKey`, the client builds and the app starts in keyless mode: every single-key lookup, through a generated accessor, `Translations.Get`, or `ITranslationToolsClient.GetAsync`, answers with the Local fallback (the shipped value for the asked locale, else the Neutral value) and nothing is ever sent to the service. `InitializeTranslationToolsClientAsync` sends no Declaration, preloads nothing, pushes no global placeholders, and starts no heartbeat or live updates, and logs one warning each time it runs. `WriteAsync`, `DeclareAsync`, `GetStoredValueAsync`, and `GetLocaleAsync` throw `InvalidOperationException` before any request. A present `ApiKey` wins over the option, and without the option a blank key fails as before. Depend on 4.2.0 for it. The package readme gains a section for running without an API key.

## 2026-11-18: Plural values render in the form for a number

A key whose value is one ICU plural argument, such as `{count, plural, =0 {Your cart is empty} one {# item in {cartName}} other {# items in {cartName}}}`, now renders in the form for the number the app passes. The source generator turns such a key into a method with a `long` number first (named after the argument) and one `string` parameter per token in any form, so `Localizations.Cart_ItemCount(count: 5, cartName: "Groceries")` returns "5 items in Groceries". The client picks the form by exact case first, then by the CLDR cardinal category of the rendered locale, and prints the number with the locale's digit grouping. `Translations.GetWithPlaceholders` and `GetWithPlaceholdersAsync` gain overloads that take a `long?` number, and the dynamic-key builder gains `SetPluralNumber`. A Plural rendered without a number logs a warning and shows the `other` form; a value that is not a Plural renders as before. An app build with an older client shows the raw ICU text of a Plural value, so put a Plural on a new key. Depend on 4.1.0 for it. The package readme gains a section for Plurals.

## 2026-11-18: Packages target .NET 10 and .NET 11, drop .NET 8 and 9

`mvdmio.TranslationTools.Client` and `mvdmio.TranslationTools.Tool` now target `net10.0` and `net11.0`; `net8.0` and `net9.0` are gone, so apps and tool installs on .NET 8 or 9 stay on 3.x. The source generator still targets `netstandard2.0`. No API change. Depend on 4.0.0 for it.

## 2026-11-17: translations pull --prune is hidden and does nothing

`translations pull --prune` is hidden from `translations pull --help` and does nothing: a pull with the flag behaves exactly like a pull without it and prints no "not fully implemented" message. The flag never deleted anything. Every pull already rewrites each locale `.resx` file the service holds values for, so it drops entries the service no longer holds; a pull never writes the Neutral file and deletes no file. Existing scripts that pass the flag keep working. The tool readme and the root readme no longer describe a destructive pull. Depend on 3.12.2 for it.

## 2026-11-17: translations push --prune is hidden and does nothing

`translations push --prune` is hidden from `translations push --help` and does nothing: a push with the flag behaves exactly like a push without it and prints no warning. The service has not pruned on push since 2026-06-27, so the flag already had no effect. Existing scripts that pass the flag keep working, and the push request no longer carries a `prune` field. The tool readme and the root readme no longer describe a destructive push; they now explain how a deleted key leaves the service: the key leaves its Environment once 7 days of Declarations pass without it, the service deletes it 24 hours after no Environment holds it, and `translations pull` still returns it until then. Depend on 3.12.1 for it.

## 2026-11-06: The client declares keys, writes values, and reads a stored value at runtime

`ITranslationToolsClient` gains three calls for keys an app creates while it runs, under any Origin. `DeclareAsync` adds keys to the Environment without overwriting a stored value and renews their 7-day expiry. `WriteAsync` overwrites values, keeps the previous text in history, queues Auto-translation, opens Review requests, and the client's own cache answers the written text at once. `GetStoredValueAsync` answers the text the service stores for one key and locale, null for nothing stored, always asks the service, and always throws when it cannot answer, whatever `ThrowOnLookupError` says. All three throw on failure, unlike a lookup. The startup Declaration and `GetAsync` are unchanged. Depend on 3.12.0 for them. The package readme gains a section for runtime keys.

## 2026-10-30: Workers preload the Default locale, and a Generic Host worker can initialize the client

A worker that runs under the invariant culture and names no supported locales now preloads the Default locale (`en` unless the app sets another) when the client initializes, so its lookups answer from the cache instead of one request per key. An invariant entry in `SupportedLocales` preloads the Default locale too, and a locale that resolves to the same name as an earlier one is fetched once. An app whose locales all have names preloads what it did before. `InitializeTranslationToolsClientAsync` now extends `IHost` instead of `WebApplication`, so a Generic Host worker calls it the same way a web app does and gets the Declaration, the Preload, the global placeholder push, the heartbeat, and live updates; every existing web app call compiles unchanged. The package readme gains a section for worker and console apps.

## 2026-10-24: CLI reads the API key from TRANSLATIONS_API_KEY

`translations pull` and `translations push` now read the project API key from the `TRANSLATIONS_API_KEY` environment variable when `.mvdmio-translations.yml` has no `apiKey`. A key in the file still wins, so a repo can commit the file without the key. When neither holds a key, the command stops and names both places. `translations init` no longer writes an `apiKey` line and says the key can come from `TRANSLATIONS_API_KEY`.

## 2026-10-21: Failed startup request keeps the heartbeat and live updates

A request that fails while the application starts, such as a `502` from TranslationTools during a deploy, now costs a logged warning and no longer stops the rest of startup. A locale that cannot be preloaded is logged by name, the next locale is still preloaded, and a failed push of the global placeholders is logged as well. The heartbeat and live updates start anyway, and a locale that failed to preload is fetched by the first lookup that needs it. Before, the first failed request stopped startup: the Environment sent no heartbeat and received no live updates until the application restarted.

## 2026-10-11: Initialize keeps Environment keys

When the client initializes, it now sends every translation key from the application's `.resx` files to the Environment, before it loads the locales. A name like `production` no longer loses half its keys on every second start, and values edited in TranslationTools are no longer overwritten. Keys from `.resx` files in class libraries are included too, even when no code from the library has run yet.

## 2026-10-10: Generator keeps differently cased locale values

The source generator now matches translation keys without regard to case. When a locale `.resx` file spells a key in a different case than the default-locale file, the generated local fallback holds that locale's value, and the catalog holds one entry with every value under the default-locale file's casing. Users see the translated text when the service cannot answer, and initialize sends every value for a missing key.

## 2026-10-10: Push keeps differently cased locale values

`translations push` now matches translation keys without regard to case. When a locale `.resx` file spells a key in a different case than the default-locale file, push sends that locale's value instead of dropping it, under the default-locale file's casing. Each key is sent once per locale, so the push count matches what the service receives.

## 2026-10-10: Keys match without regard to case

The client now matches translation keys without regard to case, as the service does. A lookup for `Action.Edit` is answered from a cached `action.edit`, so no call goes to the service and rendering does not wait on one. The value that comes back holds the key in the casing the service stores.

## 2026-09-15: Initialize sends missing keys

When the client initializes and every locale preload succeeds, it sends every missing key from the application's `.resx` files, with the Neutral value and any sibling-locale values the app shipped. Keys already on the service stay as they are. A failed send is logged and the application still starts.

## 2026-09-15: Illegal Environment names fail locally

The client now rejects an illegal Environment name when you construct it. The exception names the allowed characters and the 64-character limit. The CLI tool applies the same check before a push, so a name like `prod:sha` fails locally and never calls the API.
