using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Context;
using MedAgent.Core.Diagnostics;
using MedAgent.Core.Extensions;
using MedAgent.Core.Models;
using MedAgent.Core.Permissions;
using MedAgent.Core.Recipes;
using MedAgent.Core.Records;
using MedAgent.Core.Sessions;
using MedAgent.Core.Skills;
using MedAgent.Core.Tools;
using MedAgent.Core.Works;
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
        // Le skill e le cose da fare: gruppi di strumenti che ci sono solo quando servono.
        services.AddSingleton(provider => new SkillCatalog(
            paths, options, provider.GetRequiredService<IChatClient>(), provider.GetRequiredService<ILoggerFactory>(), provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IToolSource>(provider => provider.GetRequiredService<SkillCatalog>());
        services.AddSingleton<IToolSource>(_ => new TodoToolSource(options.Tools));
        services.AddSingleton(_ => new ModelCatalog(paths, options));
        services.AddSingleton<IConversationFactory, ConversationFactory>();
        services.AddSingleton(_ => new SettingsWriter(paths, options));

        // Le schede dei documenti: estrazione, coda della cartella di arrivo, scrittura guidata.
        // La tastiera è dell'applicazione (c'è solo su Windows): senza, restano i pulsanti Copia.
        services.AddSingleton<IRecordExtractor>(provider => new RecordExtractor(
            provider.GetRequiredService<IChatClient>(), provider.GetRequiredService<IDocumentReader>(), paths, provider.GetRequiredService<TimeProvider>(),
            () => options.Model.RecordsModelId));
        services.AddSingleton(provider => new WriteLog(paths, provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(provider => new RecordWorklist(
            paths,
            provider.GetRequiredService<IRecordExtractor>(),
            provider.GetRequiredService<ISessionProtector>(),
            provider.GetRequiredService<WriteLog>(),
            provider.GetRequiredService<ILogger<RecordWorklist>>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(provider => new RecordService(
            provider.GetRequiredService<RecordWorklist>(), provider.GetService<IKeyboard>(), provider.GetRequiredService<WriteLog>()));

        // I lavori: partono all'ora stabilita e girano uno alla volta (funzione 003).
        services.AddSingleton<WorkStore>();
        services.AddSingleton<WorkEngine>();
        return services;
    }
}
