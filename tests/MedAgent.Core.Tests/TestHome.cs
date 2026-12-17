using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Models;
using MedAgent.Core.Permissions;
using MedAgent.Core.Sessions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MedAgent.Core.Tests;

/// <summary>Una cartella di MedAgent temporanea con i servizi veri e il motore finto.</summary>
internal sealed class TestHome : IAsyncDisposable
{
    private ServiceProvider? _services;

    private readonly Action<IServiceCollection>? _services0;

    public TestHome(Action<MedAgentOptions>? configure = null, Action<IServiceCollection>? services = null)
    {
        _services0 = services;
        Directory = System.IO.Directory.CreateTempSubdirectory("medagent-prova-").FullName;
        Paths = new AppPaths(Path.Combine(Directory, "casa"));
        Work = System.IO.Directory.CreateDirectory(Path.Combine(Directory, "lavoro")).FullName;
        Engine = new FakeEngine();
        Options = new MedAgentOptions();
        Options.Model.Port = Engine.Port;
        Options.Model.MaxRetries = 2;
        configure?.Invoke(Options);
    }

    public string Directory { get; }

    public string Work { get; }

    public AppPaths Paths { get; }

    public FakeEngine Engine { get; }

    public MedAgentOptions Options { get; }

    public ServiceProvider Services => _services ??= Build();

    public IConversationFactory Conversations => Services.GetRequiredService<IConversationFactory>();

    public ISessionStore Sessions => Services.GetRequiredService<ISessionStore>();

    public PermissionStore Permissions => Services.GetRequiredService<PermissionStore>();

    public Task<IConversation> NewConversationAsync(ConversationRequest? request = null) =>
        Conversations.CreateAsync(request ?? new ConversationRequest(WorkingDirectory: Work));

    public string WriteFile(string name, string content)
    {
        var path = Path.Combine(Work, name);
        File.WriteAllText(path, content);
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        await Engine.DisposeAsync();
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
            // Cartella temporanea: la pulisce il sistema.
        }
    }

    private ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddMedAgent(Paths, Options);
        // Senza attese tra un tentativo e l'altro: le prove non devono dormire.
        services.AddSingleton<IChatClient>(provider =>
            new LocalChatClient(Options.Model, provider.GetRequiredService<ILogger<LocalChatClient>>()) { RetryDelay = TimeSpan.Zero });
        _services0?.Invoke(services);
        return services.BuildServiceProvider();
    }
}

internal static class EventExtensions
{
    /// <summary>Raccoglie tutti gli eventi di un turno.</summary>
    public static async Task<List<AgentEvent>> CollectAsync(this IAsyncEnumerable<AgentEvent> events)
    {
        var list = new List<AgentEvent>();
        await foreach (var item in events)
        {
            list.Add(item);
        }

        return list;
    }

    public static string Text(this IEnumerable<AgentEvent> events) => string.Concat(events.OfType<TextDelta>().Select(e => e.Text));

    public static string Reasoning(this IEnumerable<AgentEvent> events) => string.Concat(events.OfType<ReasoningDelta>().Select(e => e.Text));

    public static TurnOutcome Outcome(this IEnumerable<AgentEvent> events) => events.OfType<TurnCompleted>().Single().Outcome;
}
