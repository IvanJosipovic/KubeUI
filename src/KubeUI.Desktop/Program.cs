using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using KubernetesClient.Informer.Client;
using KubeUI.App;
using KubeUI.App.Infrastructure;
using KubeUI.App.Infrastructure.DependencyInjection;
using KubeUI.App.Infrastructure.Mcp;
using KubeUI.App.Infrastructure.Platform;
using KubeUI.App.Options;
using KubeUI.App.Services.Settings;
using KubeUI.Features.AI.Diagnostics;
using KubeUI.Features.AI.Mcp;
using KubeUI.Features.AI.Mcp.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NReco.Logging.File;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using SVCSystems.Avalonia.CSharpUI;
using Velopack;


namespace KubeUI.Desktop;

internal static class Program
{
    public static ActivitySource Source { get; } = new ActivitySource("com.KubeUI.Desktop", "1.0.0");

    [STAThread]
    public static async Task Main(string[] args)
    {
        VelopackApp.Build().Run();

        EnsureMacOsPath();

        using var host = CreateHostBuilder(args).Build();
        host.Services.ConfigureKubeUIKubernetesJsonLogging();
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("KubeUI.Desktop.Program");
        using var lifetime = new ClassicDesktopStyleApplicationLifetime
        {
            Args = args
        };
        Task? hostStopTask = null;

        host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(() =>
        {
            hostStopTask ??= StopHostAndShutdownAvaloniaAsync(host, () => lifetime.TryShutdown());
        });

        try
        {
            StartHostAfterAvaloniaSetup(
                host,
                () => CreateAppBuilder(host.Services, registerAvaloniaShutdown: false).SetupWithLifetime(lifetime),
                () => lifetime.Start(args),
                logger);
        }
        finally
        {
            logger.LogInformation("Avalonia lifetime ended; stopping host");
            if (hostStopTask is null)
            {
                host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
            }

            try
            {
                await hostStopTask!.ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Host shutdown failed");
            }
        }
    }

    internal static AppBuilder CreateAppBuilder(
        IServiceProvider services,
        Func<AppBuilder, AppBuilder>? configurePlatform = null,
        bool enableDevelopmentTools = true,
        bool registerAvaloniaShutdown = true)
    {
        if (registerAvaloniaShutdown)
            RegisterAvaloniaShutdown(services);

        var builder = AppBuilder.Configure(() => new App.App(services));
        builder = (configurePlatform ?? (static builder => builder.UsePlatformDetect()))(builder);

        builder = builder
            .ConfigureFonts(fontManager => fontManager.AddFontCollection(new CascadiaMonoFontCollection()))
            .WithInterFont()
            .UseServiceProvider(services)
            .UseControlFactory(type => CreateComponentControl(type, services))
            .UseViewInitializationStrategy(ViewInitializationStrategy.Lazy);
#if DEBUG
        if (enableDevelopmentTools)
        {
            builder = builder.UseHotReload();
        }
#endif
        return builder;
    }

    internal static Task StopHostAndShutdownAvaloniaAsync(IHost host, Action shutdownAvalonia)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(shutdownAvalonia);

        return Task.Run(async () =>
        {
            try
            {
                await host.StopAsync().ConfigureAwait(false);
            }
            finally
            {
                Dispatcher.UIThread.Post(shutdownAvalonia);
            }
        });
    }

    /// <summary>
    /// Creates a CSharpUI component control from the application's service provider.
    /// </summary>
    /// <param name="type">Component control type requested by the CSharpUI view factory.</param>
    /// <param name="services">Application services used to construct the control.</param>
    /// <returns>The created control.</returns>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2067",
        Justification = "SVCSystems.Avalonia.CSharpUI exposes the control factory as an unannotated Func<Type, Control>. KubeUI declares no ComponentBase types, so this reflection path is unreachable; all views are resolved through the generated ViewLocator factories.")]
    private static Control CreateComponentControl(Type type, IServiceProvider services)
        => (Control)ActivatorUtilities.CreateInstance(services, type);

    internal static void StartHostAfterAvaloniaSetup(
        IHost host,
        Action setupAvalonia,
        Action runAvalonia,
        ILogger logger)
    {
        try
        {
            setupAvalonia();
            host.Start();
            runAvalonia();
        }
        catch (Exception exception)
        {
            logger.LogCritical(exception, "Avalonia startup failed");
            throw;
        }
    }

    internal static void RegisterAvaloniaShutdown(IServiceProvider services, Action? shutdownAvalonia = null)
    {
        shutdownAvalonia ??= static () =>
        {
            static void ShutdownAvalonia()
            {
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                    desktop.TryShutdown();
            }

            if (Dispatcher.UIThread.CheckAccess())
                ShutdownAvalonia();
            else
                Dispatcher.UIThread.Post(ShutdownAvalonia);
        };

        services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(shutdownAvalonia);
    }

    internal static HostApplicationBuilder CreateHostBuilder(
        string[] args,
        bool includeOptionalServices = true,
        Action<IServiceCollection>? configureServices = null,
        SettingsPersistenceData? settingsOverride = null)
    {
        return CreateDesktopHostBuilder(args, includeOptionalServices, configureServices, null, null, settingsOverride);
    }

    private static HostApplicationBuilder CreateDesktopHostBuilder(
        string[] args,
        bool includeOptionalServices,
        Action<IServiceCollection>? configureServices,
        int? mcpPortOverride,
        bool? mcpEnabledOverride,
        SettingsPersistenceData? settingsOverride = null)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            ApplicationName = "KubeUI",
            Args = args
        });

        builder.Logging.SetMinimumLevel(LogLevel.Debug);

        var settings = settingsOverride ?? SettingsPersistenceLoader.Load();

        // A settings file can explicitly contain null for Settings, Appearance, or PreviewFeatures,
        // which bypasses the property initializers. Fall back to defaults so startup cannot fault.
        var appSettings = settings.Settings ?? new Settings();
        settings.Settings = appSettings;
        builder.Services.AddKubeUIAppServices(appSettings.PreviewFeatures ?? new FeatureSettings());

        if (mcpEnabledOverride ?? appSettings.McpServerEnabled)
            builder.Services.AddKubeUIMcpServer<McpTools>(
                mcpPortOverride ?? appSettings.McpServerPort,
                McpToolJsonSerializationContext.CreateSerializerOptions(),
                static (services, port) => new McpServerHostedService(services, port));

        if (includeOptionalServices && settings.Settings.TelemetryEnabled)
            builder.Services.AddTelemetry();

        if (includeOptionalServices && settings.Settings.LoggingEnabled)
            builder.Services.AddFileLogging();

        configureServices?.Invoke(builder.Services);
        return builder;
    }

    /// <summary>
    /// Builds and starts the desktop application host. MCP bind failure does not stop desktop startup.
    /// </summary>
    internal static IHost CreateStartedHost(
        string[] args,
        bool includeOptionalServices = true,
        Action<IServiceCollection>? configureServices = null,
        int? mcpPortOverride = null,
        bool? mcpEnabledOverride = null)
    {
        var hostBuilder = CreateDesktopHostBuilder(
            args,
            includeOptionalServices,
            configureServices,
            mcpPortOverride,
            mcpEnabledOverride);
        // Tests use this helper only; keep streamed MCP responses from stretching each host teardown to the full shutdown grace period.
        hostBuilder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(1));
        var host = hostBuilder.Build();
        // Report Kubernetes types that still fall back to reflection-based serialization so the
        // remaining source-generation gaps are visible in the logs.
        host.Services.ConfigureKubeUIKubernetesJsonLogging();
        host.Start();
        return host;
    }

    internal static bool IsPortBindFailure(Exception exception)
    {
        return exception switch
        {
            SocketException => true,
            AggregateException aggregate => aggregate.InnerExceptions.Any(IsPortBindFailure),
            _ when exception.InnerException is not null => IsPortBindFailure(exception.InnerException),
            _ => false
        };
    }

    private static IServiceCollection AddFileLogging(this IServiceCollection services)
    {
        services.AddLogging(loggingBuilder =>
        {
            var settingsDirectory = SettingsPersistenceLoader.SettingsDirectory;
            if (SettingsPersistenceLoader.EnsureDirectoryExists())
            {
                loggingBuilder.AddFile(Path.Combine(settingsDirectory, "app.log"), x =>
                {
                    x.Append = false;
                    x.FileSizeLimitBytes = 1024L * 1024 * 1024;
                    x.MaxRollingFiles = 2;
                });
            }
        });

        return services;
    }

    private static IServiceCollection AddTelemetry(this IServiceCollection services)
    {
        var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

#if !DEBUG
        const string key = "ff9c67da-5f13-46e9-9450-7e1dda139c08";
        services.AddLogging(x => x.AddFilter<OpenTelemetryLoggerProvider>("*", LogLevel.Warning));
#endif

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService("Desktop", "com.KubeUI.Desktop", serviceVersion: version)
                .AddOperatingSystemDetector()
                .AddHostDetector()
                .AddAttributes(new Dictionary<string, object>(StringComparer.Ordinal)
                {
#if DEBUG
                    { "deployment.environment", "Development" },
#else
                    { "deployment.environment", "Production" },
#endif
                }))
            .WithLogging(loggingProvider =>
            {
                loggingProvider.AddOtlpExporter(e =>
                {
#if DEBUG
                    e.Endpoint = new Uri("http://localhost:4317");
#else
                    e.Endpoint = new Uri("https://otel-grpc.kubeui.com");
                    e.Headers = $"x-otlp-api-key={key}";
#endif
                });
            },
            opt =>
            {
                opt.IncludeFormattedMessage = true;
                opt.IncludeScopes = true;
            })
            .WithMetrics(meterProvider =>
            {
                meterProvider
                    .AddProcessInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(Instrumentation.MeterName)
                    .AddOtlpExporter((e, readerOptions) =>
                    {
#if DEBUG
                        e.Endpoint = new Uri("http://localhost:4317");
#else
                        e.Endpoint = new Uri("https://otel-grpc.kubeui.com");
                        e.Headers = $"x-otlp-api-key={key}";
#endif
                    });
            })
#if DEBUG
            .WithTracing(tracingProvider =>
            {
                tracingProvider
                    .AddSource(Source.Name)
                    .AddSource(AgentActivitySource.SourceName)
                    .AddSource(KubeUIAvaloniaServiceCollectionExtensions.KubernetesActivitySourceName)
                    .AddSource(Instrumentation.SourceName)
                    .AddSource(InformerDiagnostics.ActivitySourceName)
                    .AddHttpClientInstrumentation()
                    .AddOtlpExporter(e =>
                    {
                        e.Endpoint = new Uri("http://localhost:4317");
                    });
            })
#endif
            ;

        return services;
    }

    private static void EnsureMacOsPath()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        var path = BuildMacOsPath(Environment.GetEnvironmentVariable("PATH"));

        // Set the managed PATH first. Unix Process.Start resolves bare exec commands (for example a
        // kubeconfig's kubelogin plugin) from .NET's cached environment, and that path already worked.
        Environment.SetEnvironmentVariable("PATH", path);

        // The managed setter does not touch the native environ. Helm.NET's Go shim snapshots the native
        // environment when its runtime initialises, so a GUI-launched app's default PATH
        // (/usr/bin:/bin:/usr/sbin:/sbin) leaves client-go credential plugins unresolvable. Write the
        // native value too, before any native module loads. Best effort: a native failure must not
        // undo the managed PATH above.
        try
        {
            NativeEnvironment.SetVariable("PATH", path);
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Unable to set the native PATH: {exception.Message}");
        }
    }

    internal static string BuildMacOsPath(string? existingPath)
    {
        var macOsDefaultPaths = new[]
        {
            "/opt/homebrew/bin",
            "/opt/homebrew/sbin",
            "/usr/local/bin",
            "/usr/bin",
            "/bin",
            "/usr/sbin",
            "/sbin"
        };

        var paths = existingPath?
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList()
            ?? [];

        foreach (var macOsPath in macOsDefaultPaths)
        {
            if (!paths.Contains(macOsPath, StringComparer.Ordinal))
                paths.Add(macOsPath);
        }

        return string.Join(Path.PathSeparator, paths);
    }

    private static class NativeEnvironment
    {
        [DllImport("libc", EntryPoint = "setenv")]
        private static extern int SetEnv(byte[] name, byte[] value, int overwrite);

        internal static void SetVariable(string name, string value)
        {
            // setenv expects NUL-terminated UTF-8 byte strings on Unix.
            var nameBytes = Encoding.UTF8.GetBytes(name + "\0");
            var valueBytes = Encoding.UTF8.GetBytes(value + "\0");
            if (SetEnv(nameBytes, valueBytes, overwrite: 1) != 0)
                throw new InvalidOperationException($"Failed to set native environment variable '{name}'.");
        }
    }
}
