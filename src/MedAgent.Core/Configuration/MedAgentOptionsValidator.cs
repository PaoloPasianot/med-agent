using MedAgent.Core.Models;
using Microsoft.Extensions.Options;

namespace MedAgent.Core.Configuration;

/// <summary>Controlla la configurazione all'avvio (FR-080, FR-001).</summary>
public sealed class MedAgentOptionsValidator : IValidateOptions<MedAgentOptions>
{
    public ValidateOptionsResult Validate(string? name, MedAgentOptions options)
    {
        var errors = new List<string>();
        var model = options.Model;
        if (!LoopbackGuard.IsLoopback(model.Host))
        {
            errors.Add($"Model:Host = \"{model.Host}\": il modello deve stare su questo PC (127.0.0.1 o localhost).");
        }

        if (model.Port is < 1 or > 65535)
        {
            errors.Add($"Model:Port = {model.Port}: deve essere tra 1 e 65535.");
        }

        if (model.ContextTokens < 1024)
        {
            errors.Add($"Model:ContextTokens = {model.ContextTokens}: deve essere almeno 1024.");
        }

        if (model.MaxOutputTokens < 1 || model.MaxOutputTokens >= model.ContextTokens)
        {
            errors.Add($"Model:MaxOutputTokens = {model.MaxOutputTokens}: deve essere tra 1 e il contesto ({model.ContextTokens}).");
        }

        if (string.IsNullOrWhiteSpace(model.ModelId))
        {
            errors.Add("Model:ModelId è vuoto.");
        }

        if (options.Agent.MaxToolIterations is < 1 or > 100)
        {
            errors.Add($"Agent:MaxToolIterations = {options.Agent.MaxToolIterations}: deve essere tra 1 e 100.");
        }

        if (options.Agent.CompactionThreshold is <= 0 or > 1)
        {
            errors.Add($"Agent:CompactionThreshold = {options.Agent.CompactionThreshold}: deve essere tra 0 e 1.");
        }

        if (options.Tools.MaxOutputChars < 1000)
        {
            errors.Add($"Tools:MaxOutputChars = {options.Tools.MaxOutputChars}: deve essere almeno 1000.");
        }

        foreach (var (key, value) in new[]
                 {
                     ("Typing:WriteKey", options.Typing.WriteKey), ("Typing:SkipKey", options.Typing.SkipKey), ("Typing:BackKey", options.Typing.BackKey),
                     ("Works:StopKey", options.Works.StopKey),
                 })
        {
            try
            {
                Records.Hotkey.Parse(value ?? "");
            }
            catch (Records.RecordException e)
            {
                errors.Add($"{key}: {e.Message}.");
            }
        }

        foreach (var extension in options.Extensions)
        {
            if (string.IsNullOrWhiteSpace(extension.Name) || string.IsNullOrWhiteSpace(extension.Command))
            {
                errors.Add("Extensions: ogni estensione vuole un nome (Name) e un comando (Command).");
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
