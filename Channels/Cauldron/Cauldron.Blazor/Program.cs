using System.Globalization;
using System.Net.Mime;
using Cauldron.Blazor.Interfaces;
using Cauldron.Blazor.Services;
using Cauldron.Services;
using Cauldron.Services.Abstractions;
using Cauldron.Services.Handlers;
using Cauldron.Services.Interfaces;
using Cauldron.Services.Messages;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.AI;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

// Invariant before anything else runs, so no thread or circuit inherits the host's locale: the page
// reads the same on a workstation set to it-IT and in a container with no LANG at all.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

// Cauldron, Morgana's reference web channel: the configuration is checked first, then the services and the pipeline.
WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// ============================================================================
// 0. CONFIGURATION GATE - THE CHECKS CAULDRON CANNOT RUN WITHOUT
// ============================================================================
// Backend address, signing key, image domains, the OpenTelemetry endpoint (while the
// exporter is on) and Morgana's voice (while she has one) are each fatal on their own: without the first two Cauldron serves a
// chat that can neither reach Morgana nor be trusted by it.
// Refused here, every problem named at once, rather than one failed request at
// a time once visitors are already on the page. There is no callback address to
// check: replies are pushed down the hub connection Cauldron itself opens.

// An address Cauldron can actually dial, for the REST calls and for the hub alike: anything
// else (a bare host:port, a path, a scheme nobody serves) is parsed happily and only fails
// once the first call is already on its way.
static bool IsReachableUrl(string? value) =>
    Uri.TryCreate(value, UriKind.Absolute, out Uri? url)
    && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);

// The domains Cauldron shows images from: the gate refuses a malformed list before the CSP is built from it.
string[] trustedImageDomains = builder.Configuration.GetSection("Cauldron:TrustedImageDomains").Get<string[]>() ?? [];

// The vendors that can speak for Morgana, each a plugin of its own: Cauldron knows none of them by name.
List<MorganaTextToSpeechModel> textToSpeechModels;

// The container is not built yet, so what the plugins did at loading is told by a console logger that lives as long as the scan.
using (ILoggerFactory bootstrapLoggerFactory = LoggerFactory.Create(logging => logging.AddConsole()))
{
    textToSpeechModels = MorganaTextToSpeechModel.LoadPlugins(
        builder.Configuration.GetSection("Cauldron:Plugins:Directories").Get<string[]>() ?? [],
        bootstrapLoggerFactory.CreateLogger("Cauldron"));
}

// The vendor that this installation chose, any casing; null when no plugin answers to that name, which the gate refuses.
IConfigurationSection textToSpeechSection = builder.Configuration.GetSection("Cauldron:TextToSpeech");
MorganaTextToSpeechModel? textToSpeechModel = textToSpeechModels.FirstOrDefault(
    model => string.Equals(model.Provider, textToSpeechSection["Provider"], StringComparison.OrdinalIgnoreCase));

// Morgana's voice, read here because the gate, the services and the endpoint below all depend on it.
TextToSpeechSettings textToSpeech = TextToSpeechSettings.Read(textToSpeechSection, textToSpeechModel?.GetListedVoice(textToSpeechSection["Options:ModelId"]));

// One entry per setting: null when it holds, the refusal to print otherwise.
string?[] requiredSettings =
[
    IsReachableUrl(builder.Configuration["Cauldron:MorganaURL"])
        ? null
        : "Cauldron:MorganaURL must be Morgana's absolute http(s) base URL (for example https://localhost:5001).",
    // The shipped value is a marker, not a key: left in place it buys a 401 from Morgana at the
    // first conversation, where the reason is far less obvious than it is here.
    MorganaTextToSpeechModel.IsSupplied(builder.Configuration["Cauldron:Authentication:SymmetricKey"])
        ? null
        : "Cauldron:Authentication:SymmetricKey is required and must match Morgana's Authentication:Issuers entry for Name=cauldron. Supply it through user-secrets or an environment variable.",
    // An entry that is not a bare host would yield a malformed CSP or silently match no image at all.
    trustedImageDomains.All(domain => Uri.CheckHostName(domain) == UriHostNameType.Dns)
        ? null
        : "Cauldron:TrustedImageDomains must list bare host names (for example raw.githubusercontent.com), with no scheme, port or path.",
    // The exporter has nowhere to send the image events without an endpoint it can dial.
    !builder.Configuration.GetValue<bool>("Cauldron:OpenTelemetry:Enabled") || IsReachableUrl(builder.Configuration["Cauldron:OpenTelemetry:OtlpEndpoint"])
        ? null
        : "Cauldron:OpenTelemetry:OtlpEndpoint must be the collector's absolute http(s) URL (for example http://localhost:4317) while Cauldron:OpenTelemetry:Enabled is true.",
    // Cauldron ships with no vendor chosen, so the voice is checked only in an installation that wants it.
    !textToSpeech.Enabled || textToSpeechModel is not null
        ? null
        : $"Cauldron:TextToSpeech:Provider is '{textToSpeech.Provider}', which no plugin serves, while Cauldron:TextToSpeech:Enabled is true. Supply it through user-secrets or an environment variable. The vendors found are: {(textToSpeechModels.Count > 0 ? string.Join(", ", textToSpeechModels.Select(model => model.Provider)) : "none")}. A plugin that failed to load is told in the log above.",
    // Two vendors under one name would leave the choice, along with whose key is spent, to the order of the files.
    .. textToSpeechModels.GroupBy(model => model.Provider, StringComparer.OrdinalIgnoreCase)
        .Where(namesakes => textToSpeech.Enabled && namesakes.Count() > 1)
        .Select(namesakes => $"The voice provider '{namesakes.Key}' is brought by more than one plugin while Cauldron:TextToSpeech:Enabled is true. The log above tells which files they were loaded from: keep one."),
    // What a connection needs is known to its vendor alone.
    .. textToSpeechModel?.ValidateConnection(textToSpeechSection.GetSection("Connection"))
        .Where(_ => textToSpeech.Enabled)
        .Select(problem => $"Cauldron:TextToSpeech:Connection:{problem}") ?? [],
    !textToSpeech.Enabled || (MorganaTextToSpeechModel.IsSupplied(textToSpeech.Options.ModelId) && MorganaTextToSpeechModel.IsSupplied(textToSpeech.Options.VoiceId))
        ? null
        : "Cauldron:TextToSpeech:Options must name both a ModelId and a VoiceId while Cauldron:TextToSpeech:Enabled is true. Supply them through user-secrets or environment variables.",
    !textToSpeech.Enabled || textToSpeech.Reliability.TimeoutSeconds > 0
        ? null
        : "Cauldron:TextToSpeech:Reliability:TimeoutSeconds must be greater than zero while Cauldron:TextToSpeech:Enabled is true.",
    // Below zero not even the first call would leave, so every reply would stay mute.
    !textToSpeech.Enabled || textToSpeech.Reliability.MaxRetries >= 0
        ? null
        : "Cauldron:TextToSpeech:Reliability:MaxRetries must be zero or greater while Cauldron:TextToSpeech:Enabled is true.",
    // A budget with no price to measure it would never be spent. Without a vendor or a model there is no price to look for yet.
    !textToSpeech.Enabled || !textToSpeech.DustLimiting.Enabled || textToSpeechModel is null || !MorganaTextToSpeechModel.IsSupplied(textToSpeech.Options.ModelId)
    || textToSpeech.Pricing is { UsdPerMillionCharacters: >= 0, UsdPerMinute: >= 0 } and not { UsdPerMillionCharacters: 0, UsdPerMinute: 0 }
        ? null
        : $"Cauldron:TextToSpeech:Options:ModelId '{textToSpeech.Options.ModelId}' has no usable price while Cauldron:TextToSpeech:DustLimiting:Enabled is true. Choose a model that the voices.json of {textToSpeech.Provider} lists or declare Cauldron:TextToSpeech:Pricing, with UsdPerMillionCharacters, UsdPerMinute or both."
];
// Every problem is named at once and the process stops before serving anything.
if (requiredSettings.Any(problem => problem is not null))
{
    Console.Error.WriteLine("Cauldron cannot start with the configuration it was given:");
    foreach (string problem in requiredSettings.OfType<string>())
        Console.Error.WriteLine($"  - {problem}");

    // Whatever started the process (Docker, a service manager) has to see that it failed.
    Environment.ExitCode = 1;
    return;
}

// ============================================================================
// 1. BLAZOR SERVER CONFIGURATION
// ============================================================================
// The chat's state lives on the server and the page receives its updates over Blazor's own connection.

// Razor Pages serve the single _Host.cshtml that hosts the chat.
builder.Services.AddRazorPages();

// Blazor Server keeps one circuit per visitor, which every scoped service below lives in.
builder.Services.AddServerSideBlazor();

// ============================================================================
// 2. HTTP CLIENT CONFIGURATION
// ============================================================================
// Every REST call to Morgana goes to Cauldron:MorganaURL with a token Cauldron signs itself.

// Signs every request with a short-lived token under the key that Morgana lists for the cauldron issuer.
builder.Services.AddTransient<MorganaAuthHandler>();

// The one client that reaches Morgana, its address checked by the gate above.
builder.Services.AddHttpClient("Morgana", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Cauldron:MorganaURL"]!);
}).AddHttpMessageHandler<MorganaAuthHandler>();

// A service that asks for a plain HttpClient receives the signed one.
builder.Services.AddScoped(sp =>
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("Morgana"));

// The one client that reaches the vendor of Morgana's voice, with no token of Cauldron's on it. A reply sounds for as long as it
// needs, so no limit is set on the whole call: the voice gives up on a silence instead.
builder.Services.AddHttpClient("TextToSpeech", client => client.Timeout = Timeout.InfiniteTimeSpan);

// ==============================================================================
// 3. LOGGING INFRASTRUCTURE
// ==============================================================================
// Every service logs under the Cauldron category.
builder.Services.AddSingleton<ILogger>(sp =>
    sp.GetRequiredService<ILoggerFactory>().CreateLogger("Cauldron"));

// ==============================================================================
// 3.1 OPENTELEMETRY
// ==============================================================================
// Cauldron exports its own metrics, the security events of the images it withheld and the dust and
// failures of Morgana's voice, to an OTLP collector together with a trace of each reply she speaks. Switched off by Cauldron:OpenTelemetry:Enabled set to false.

// Nothing is registered while the exporter is off, so the counter then records into the void.
if (builder.Configuration.GetValue<bool>("Cauldron:OpenTelemetry:Enabled"))
{
    // The one meter and the one source that Cauldron owns go to the collector the gate has already validated.
    builder.Services.AddOpenTelemetry()
        .ConfigureResource(resource => resource.AddService(builder.Configuration["Cauldron:OpenTelemetry:ServiceName"] ?? "Cauldron"))
        .WithMetrics(metrics => metrics
            .AddMeter(Telemetry.CauldronMeter.Name)
            .AddOtlpExporter(otlp => otlp.Endpoint = new Uri(builder.Configuration["Cauldron:OpenTelemetry:OtlpEndpoint"]!)))
        .WithTracing(tracing => tracing
            .AddSource(Telemetry.CauldronMeter.Name)
            // The page asks for a reply through a web request that is not traced, which by default would leave the voice inside it untraced too.
            .SetSampler(new AlwaysOnSampler())
            .AddOtlpExporter(otlp => otlp.Endpoint = new Uri(builder.Configuration["Cauldron:OpenTelemetry:OtlpEndpoint"]!)));
}

// ============================================================================
// 4. CUSTOM SERVICES
// ============================================================================
// One connection to Morgana's hub per circuit, which receives the pushes of the visitor's conversation.
builder.Services.AddScoped<SignalRService>();

// The pace of the attempts to reach Morgana's hub, at first connection and after a drop; it holds no state, so every circuit shares it.
builder.Services.AddSingleton<IRetryPolicy, MorganaHubRetryPolicy>();

// The line under the glow until Morgana's first message, picked from a pool that configuration holds for every visitor.
builder.Services.AddSingleton<ILandingMessageService, LandingMessageService>();

// Decides which images Cauldron shows, from a list that configuration holds for every visitor.
builder.Services.AddSingleton<ITrustedImageDomainService, TrustedImageDomainService>();

// Converts message and rich-card Markdown to HTML, sanitizing away injected script/markup.
builder.Services.AddSingleton<IMarkdownRendererService, MarkdownRendererService>();

// Morgana's voice: the vendor that configuration names, behind the one service that decides who may listen and what it costs.
builder.Services.AddSingleton(textToSpeech);
// With the voice off nobody ever speaks, whatever vendor the configuration names.
TextToSpeechClientBuilder textToSpeechClientBuilder = builder.Services.AddTextToSpeechClient(sp => textToSpeech.Enabled && textToSpeechModel is not null
    ? textToSpeechModel.CreateTextToSpeechClient(textToSpeechSection.GetSection("Connection"), textToSpeech, sp.GetRequiredService<IHttpClientFactory>())
    : new SilentTextToSpeechClient());
// The tracing layer keeps the sound of a reply in memory until its end, which nobody should pay for without a collector to read the trace.
if (builder.Configuration.GetValue<bool>("Cauldron:OpenTelemetry:Enabled"))
    // The fingerprint of whoever speaks holds prose of the prompts, which must reach the vendor alone and never a trace.
    textToSpeechClientBuilder.UseOpenTelemetry(sourceName: Telemetry.CauldronMeter.Name, configure: otel => otel.EnableSensitiveData = false);
builder.Services.AddSingleton<IVoiceService, VoiceService>();

// The conversation id kept encrypted in the browser, which a returning visitor resumes from.
builder.Services.AddScoped<IConversationStorageService, ProtectedLocalStorageService>();

// Every REST call to Morgana for the visitor's conversation, over the signed client registered above.
builder.Services.AddScoped<IMorganaClientService, MorganaClientService>();

// Chat state, conversation lifecycle and streaming: one instance per circuit, so two browser tabs get
// separate chat state and everything here dies with the connection that owns it.
builder.Services.AddScoped<IChatStateService, ChatStateService>();
builder.Services.AddScoped<IConversationLifecycleService, ConversationLifecycleService>();
builder.Services.AddScoped<IStreamingService, StreamingService>();

// ============================================================================
// 5. APPLICATION PIPELINE
// ============================================================================
WebApplication app = builder.Build();

// Outside development a failure shows the error page and browsers are told to come back over https only.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

// The chat is served over https alone.
app.UseHttpsRedirection();

// ============================================================================
// 6. CONTENT SECURITY POLICY (frame-ancestors, img-src)
// ============================================================================
// Widget puts this app in an <iframe> on third-party sites and nothing in
// ASP.NET Core constrains framing by default, which for a chat surface is the wrong
// default in both directions: unconfigured, any site could frame it and phish through it.
//
// Closed unless configured: with no origins listed, only Cauldron's own pages may frame it
// ('self', which is what makes /widget/morgana.html work out of the box). Each origin an
// operator adds to Cauldron:Widget:AllowedEmbedOrigins is a site allowed to host the widget.
//
// An image starts a request with no click, so a URL written by anyone who influenced the model's
// reply would hand a third party whatever data was put in it. The browser therefore loads images
// only from Cauldron and from Cauldron:TrustedImageDomains, whichever component emits them.
// The sites allowed to frame Cauldron, none unless configured.
string[] allowedEmbedOrigins = app.Configuration
    .GetSection("Cauldron:Widget:AllowedEmbedOrigins")
    .Get<string[]>() ?? [];
string frameAncestors = allowedEmbedOrigins.Length > 0
    ? $"frame-ancestors 'self' {string.Join(' ', allowedEmbedOrigins)}"
    : "frame-ancestors 'self'";

// Only Cauldron itself and the listed domains over https may serve an image.
string imageSources = string.Join(' ', ["img-src 'self'", .. trustedImageDomains.Select(domain => $"https://{domain}")]);
// Both directives travel in the one header the browser enforces, on every response.
string contentSecurityPolicy = $"{frameAncestors}; {imageSources}";
app.Use(async (context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy = contentSecurityPolicy;
    await next();
});

// The stylesheets, the script, the paintings of the room and the book, the icons and the widget's files.
app.UseStaticFiles();
app.UseRouting();

// Blazor's own connection carries the page's updates; every other route renders the single chat page.
app.MapBlazorHub();
app.MapFallbackToPage("/_Host");

// Morgana's voice, asked by speech.js with the id that the page gave the reply: an id says nothing about the words and is worth one call.
// An installation without the voice has no such address at all.
if (textToSpeech.Enabled)
{
    app.MapPost("/speech/{speechId}", async (string speechId, IVoiceService voiceService, HttpContext context) =>
    {
        // Raw samples, as every vendor's client delivers them. They are the visitor's own conversation, so nothing on the way may keep a copy.
        context.Response.ContentType = MediaTypeNames.Application.Octet;
        context.Response.Headers.CacheControl = "no-store";

        // A reply heard to its end closes like any other response.
        if (await voiceService.SpeakAsync(speechId, context.Response.Body, context.RequestAborted))
            return;

        // Broken off after the first sound, the connection is cut: a regular end would pass for the end of the reply.
        if (context.Response.HasStarted)
            context.Abort();
        // Nothing was heard: the browser learns that this reply stays to be read.
        else
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
    });
}

// A liveness probe for monitoring, with the time since start.
DateTimeOffset startedAt = DateTimeOffset.UtcNow;
app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    uptime = DateTimeOffset.UtcNow - startedAt
}));

// ============================================================================
// 7. APPLICATION STARTUP
// ============================================================================
// The plugins found above are all those installed: only this line tells which of them speaks, if any does.
ILogger startupLogger = app.Services.GetRequiredService<ILogger>();
if (textToSpeech.Enabled)
    startupLogger.LogInformation("Morgana's voice is on: {Provider} speaks with model {ModelId} and voice {VoiceId}", textToSpeech.Provider, textToSpeech.Options.ModelId, textToSpeech.Options.VoiceId);
// A silent installation says so, or a voice left off by mistake would look like one that fails.
else
    startupLogger.LogInformation("Morgana's voice is off");

// Cauldron serves until the host stops.
await app.RunAsync();