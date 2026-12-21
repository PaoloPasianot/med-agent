using System.CommandLine;
using System.Globalization;
using MedAgent.Core;
using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Models;
using MedAgent.Core.Recipes;
using MedAgent.Core.Sessions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MedAgent.Cli;

/// <summary>La riga di comando dell'agente: <c>chat</c>, <c>chiedi</c>, <c>ricetta</c>, <c>sessioni</c>, <c>stato</c> (FR-090).</summary>
internal sealed class CliApp
{
    private readonly AppPaths _paths;
    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly TextWriter _error;
    private readonly IInterrupt _interrupt;
    private readonly Action<IServiceCollection>? _configure;

    public CliApp(
        AppPaths paths, TextReader input, TextWriter output, TextWriter error, IInterrupt interrupt, Action<IServiceCollection>? configure = null)
    {
        _paths = paths;
        _input = input;
        _output = output;
        _error = error;
        _interrupt = interrupt;
        _configure = configure;
    }

    public async Task<int> RunAsync(string[] args)
    {
        var root = new RootCommand("MedAgent: l'assistente del medico, su questo PC.");

        var resume = new Option<string?>("--riprendi") { Description = "Riprende la conversazione con questo identificatore." };
        var chat = new Command("chat", "Una conversazione con l'agente (/esci per uscire).") { resume };
        chat.SetAction((parse, cancellation) => WithServicesAsync(
            services => new ConsoleChat(services, _input, _output, _error, _interrupt).RunAsync(parse.GetValue(resume), null, true, cancellation)));

        var question = new Argument<string>("domanda") { Description = "La domanda." };
        var noSave = new Option<bool>("--non-salvare") { Description = "Non salva la conversazione." };
        var ask = new Command("chiedi", "Una domanda sola; l'agente può chiedere conferma prima di un comando.") { question, noSave };
        ask.SetAction((parse, cancellation) => WithServicesAsync(async services =>
        {
            var factory = services.GetRequiredService<IConversationFactory>();
            var conversation = await factory.CreateAsync(new ConversationRequest(Persist: !parse.GetValue(noSave)), cancellation);
            return await new ConsoleChat(services, _input, _output, _error, _interrupt)
                .RunOnceAsync(conversation, parse.GetRequiredValue(question), cancellation);
        }));

        var recipeName = new Argument<string>("nome") { Description = "Il nome della richiesta pronta." };
        var recipeValues = new Argument<string[]>("parametri") { Description = "Parametri come chiave=valore.", Arity = ArgumentArity.ZeroOrMore };
        var recipe = new Command("ricetta", "Esegue una richiesta pronta della cartella ricette.") { recipeName, recipeValues };
        recipe.SetAction((parse, cancellation) => WithServicesAsync(
            services => RunRecipeAsync(services, parse.GetRequiredValue(recipeName), parse.GetValue(recipeValues) ?? [], cancellation)));

        var list = new Command("elenca", "Le conversazioni salvate, dalla più recente.");
        list.SetAction((_, cancellation) => WithServicesAsync(services => ListSessionsAsync(services, cancellation)));
        var sessionId = new Argument<string>("id") { Description = "L'identificatore della conversazione." };
        var delete = new Command("cancella", "Cancella una conversazione.") { sessionId };
        delete.SetAction((parse, cancellation) => WithServicesAsync(async services =>
        {
            await services.GetRequiredService<ISessionStore>().DeleteAsync(parse.GetRequiredValue(sessionId), cancellation);
            await _output.WriteLineAsync("Conversazione cancellata.");
            return 0;
        }));
        var purge = new Command("pulisci", "Cancella tutte le conversazioni e lo stato del prompt salvato dal motore.");
        purge.SetAction((_, cancellation) => WithServicesAsync(async services =>
        {
            await services.GetRequiredService<ISessionStore>().DeleteAllAsync(cancellation);
            await _output.WriteLineAsync("Cancellate tutte le conversazioni e il prompt di sistema salvato.");
            return 0;
        }));
        var sessions = new Command("sessioni", "Le conversazioni salvate.") { list, delete, purge };

        var status = new Command("stato", "Dice se il modello è acceso.");
        status.SetAction((_, cancellation) => WithServicesAsync(async services =>
        {
            var options = services.GetRequiredService<MedAgentOptions>();
            var ready = await services.GetRequiredService<IModelHost>().IsReadyAsync(cancellation);
            await _output.WriteLineAsync(ready
                ? $"Modello {options.Model.ModelId} attivo su {options.Model.Endpoint}"
                : "Modello spento");
            return ready ? 0 : 1;
        }));

        root.Add(chat);
        root.Add(ask);
        root.Add(recipe);
        root.Add(sessions);
        root.Add(status);

        var invocation = new InvocationConfiguration { Output = _output, Error = _error };
        return await root.Parse(args).InvokeAsync(invocation);
    }

    private async Task<int> RunRecipeAsync(IServiceProvider services, string name, string[] pairs, CancellationToken cancellation)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in pairs)
        {
            var equal = pair.IndexOf('=', StringComparison.Ordinal);
            if (equal <= 0)
            {
                await _error.WriteLineAsync($"Il parametro \"{pair}\" va scritto come chiave=valore.");
                return 2;
            }

            values[pair[..equal]] = pair[(equal + 1)..];
        }

        var catalog = services.GetRequiredService<RecipeCatalog>();
        var recipe = catalog.Load(name);
        foreach (var warning in recipe.Warnings)
        {
            await _error.WriteLineAsync("Nota: " + warning);
        }

        var rendered = await catalog.RenderAsync(recipe, values, cancellation);
        var conversation = await services.GetRequiredService<IConversationFactory>().CreateAsync(
            new ConversationRequest(ExtraInstructions: rendered.Instructions, UseTools: recipe.UseTools, Temperature: recipe.Temperature, Title: recipe.Title),
            cancellation);
        var chat = new ConsoleChat(services, _input, _output, _error, _interrupt);
        return rendered.Prompt is null
            ? await chat.RunAsync(null, conversation, true, cancellation)
            : await chat.RunOnceAsync(conversation, rendered.Prompt, cancellation);
    }

    private async Task<int> ListSessionsAsync(IServiceProvider services, CancellationToken cancellation)
    {
        var sessions = await services.GetRequiredService<ISessionStore>().ListAsync(cancellation);
        if (sessions.Count == 0)
        {
            await _output.WriteLineAsync("Nessuna conversazione salvata.");
        }

        foreach (var session in sessions)
        {
            await _output.WriteLineAsync(string.Create(CultureInfo.CurrentCulture, $"{session.Id}  {session.Updated.LocalDateTime:g}  {session.Title}"));
        }

        return 0;
    }

    /// <summary>Legge la configurazione, costruisce i servizi ed esegue; gli errori attesi diventano un messaggio e un codice.</summary>
    private async Task<int> WithServicesAsync(Func<IServiceProvider, Task<int>> action)
    {
        try
        {
            var options = MedAgentConfiguration.Load(_paths);
            var services = new ServiceCollection();
            services.AddMedAgent(_paths, options);
            _configure?.Invoke(services);
            await using var provider = services.BuildServiceProvider();
            return await action(provider);
        }
        catch (OptionsValidationException e)
        {
            await _error.WriteLineAsync("La configurazione di MedAgent ha un errore:");
            foreach (var failure in e.Failures)
            {
                await _error.WriteLineAsync("  " + failure);
            }

            return 2;
        }
        catch (Exception e) when (e is RecipeException or InvalidOperationException or TimeoutException)
        {
            await _error.WriteLineAsync("Errore: " + e.Message);
            return 1;
        }
    }
}
