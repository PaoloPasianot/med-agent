using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Context;
using MedAgent.Core.Diagnostics;
using MedAgent.Core.Extensions;
using MedAgent.Core.Models;
using MedAgent.Core.Permissions;
using MedAgent.Core.Recipes;
using MedAgent.Core.Sessions;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MedAgent.Core;

/// <summary>Registra i servizi di MedAgent nel contenitore.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Tutto ciò che serve all'agente, a partire dalla cartella di MedAgent e dalla configurazione
    /// già letta e controllata (<see cref="MedAgentConfiguration.Load"/>).
    /// </summary>
    public static IServiceCollection AddMedAgent(this IServiceCollection services, AppPaths paths, MedAgentOptions options)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(options);

        services.AddSingleton(paths);
        services.AddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        services.AddLogging(logging => logging.AddProvider(new FileLoggerProvider(paths.LogDirectory)));

        services.AddSingleton<IChatClient>(provider =>
            new LocalChatClient(options.Model, provider.GetRequiredService<ILogger<LocalChatClient>>(), timeProvider: provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IModelHost>(provider =>
            new ModelHost(options.Model, paths, provider.GetRequiredService<ILogger<ModelHost>>(), timeProvider: provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IDocumentReader>(_ => new ProcessDocumentReader(options.Tools, paths));
        services.AddSingleton(provider => new PermissionStore(paths.PermissionsFile, provider.GetRequiredService<ILogger<PermissionStore>>()));
        services.AddSingleton(provider => new PermissionPolicy(provider.GetRequiredService<PermissionStore>(), () => options.Agent.PermissionMode));
        services.AddSingleton(_ => new ContextCompaction(options.Model, options.Agent));
        services.AddSingleton(_ => new SystemPromptBuilder(options.Agent, paths));
        services.AddSingleton<ISessionProtector, SessionProtector>();
        services.AddSingleton<ISessionStore>(provider =>
            new SessionStore(paths, provider.GetRequiredService<ISessionProtector>(), provider.GetRequiredService<ILogger<SessionStore>>()));
        services.AddSingleton<ExtensionManager>();
        services.AddSingleton<AgentFactory>();
        services.AddSingleton<RecipeCatalog>();
        services.AddSingleton<IConversationFactory, ConversationFactory>();
        services.AddSingleton(_ => new SettingsWriter(paths, options));
        return services;
    }
}
