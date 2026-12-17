using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Tests;

[TestClass]
public sealed class PermissionTests
{
    private static string NewFile() => Path.Combine(Directory.CreateTempSubdirectory("medagent-permessi-").FullName, "dati", "permessi.json");

    private static AIFunction Tool(string name, ToolRisk risk) =>
        AIFunctionFactory.Create(() => "ok", new AIFunctionFactoryOptions { Name = name, AdditionalProperties = ToolMetadata.ForRisk(risk) });

    [TestMethod]
    [Description("FR-023: le scelte sopravvivono al riavvio; Mai vince su Sempre; Dimentica toglie la regola.")]
    public void Salva_e_rilegge_le_regole()
    {
        var file = NewFile();
        var store = new PermissionStore(file);
        store.AlwaysAllow("write_file");
        store.NeverAllow("windows__clicca");
        store.AlwaysAllow("cambio_idea");
        store.NeverAllow("cambio_idea");

        var reloaded = new PermissionStore(file);

        Assert.IsTrue(reloaded.IsAlwaysAllowed("write_file"));
        Assert.IsTrue(reloaded.IsNeverAllowed("windows__clicca"));
        Assert.IsTrue(reloaded.IsNeverAllowed("cambio_idea"));
        Assert.IsFalse(reloaded.IsAlwaysAllowed("cambio_idea"));
        Assert.IsFalse(File.Exists(file + ".tmp"), "la scrittura è atomica: non resta il file provvisorio");

        reloaded.Forget("write_file");
        Assert.IsFalse(new PermissionStore(file).IsAlwaysAllowed("write_file"));
    }

    [TestMethod]
    [Description("FR-023, NFR-4: un file dei permessi illeggibile è messo da parte e si riparte senza regole.")]
    [DataRow("{ \"always\": [\"shell\"")]
    [DataRow("[\"shell\"]")]
    [DataRow("")]
    public void Un_file_rovinato_non_autorizza_niente(string content)
    {
        var file = NewFile();
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);

        var store = new PermissionStore(file);

        Assert.IsEmpty(store.AlwaysAllowed);
        Assert.IsFalse(store.IsAlwaysAllowed("shell"));
        Assert.IsTrue(File.Exists(file + ".illeggibile"));
        store.AlwaysAllow("write_file");
        Assert.IsTrue(new PermissionStore(file).IsAlwaysAllowed("write_file"));
    }

    [TestMethod]
    [Description("FR-020, FR-021: chi chiede conferma, per modalità e per rischio; uno strumento senza dichiarazione è una modifica.")]
    public void Decide_chi_chiede_conferma()
    {
        var mode = PermissionMode.AskForChanges;
        var store = new PermissionStore(NewFile());
        var policy = new PermissionPolicy(store, () => mode);
        var read = Tool("read_document", ToolRisk.ReadOnly);
        var write = Tool("write_file", ToolRisk.Write);
        var shell = Tool("shell", ToolRisk.Unrestricted);
        var undeclared = AIFunctionFactory.Create(() => "ok", "sconosciuto");

        Assert.IsFalse(policy.RequiresApproval(read));
        Assert.IsTrue(policy.RequiresApproval(write));
        Assert.IsTrue(policy.RequiresApproval(shell));
        Assert.IsTrue(policy.RequiresApproval(undeclared));
        var applied = policy.Apply([read, write]);
        Assert.IsNotInstanceOfType<ApprovalRequiredAIFunction>(applied[0]);
        Assert.IsInstanceOfType<ApprovalRequiredAIFunction>(applied[1]);

        store.NeverAllow("read_document");
        Assert.IsTrue(policy.RequiresApproval(read), "una regola Mai passa dalla conferma, dove viene rifiutata");
        store.Forget("read_document");

        mode = PermissionMode.AskAlways;
        Assert.IsTrue(policy.RequiresApproval(read));
    }

    [TestMethod]
    [Description("FR-022: Consenti sempre non esiste per la shell né con un avviso; un Sempre salvato sulla shell non la autorizza.")]
    public void Consenti_sempre_ha_dei_limiti()
    {
        Assert.IsTrue(PermissionPolicy.CanAlwaysAllow(ToolRisk.Write, []));
        Assert.IsTrue(PermissionPolicy.CanAlwaysAllow(ToolRisk.ReadOnly, []));
        Assert.IsFalse(PermissionPolicy.CanAlwaysAllow(ToolRisk.Unrestricted, []));
        Assert.IsFalse(PermissionPolicy.CanAlwaysAllow(ToolRisk.Write, ["Usa la rete."]));

        var store = new PermissionStore(NewFile());
        store.AlwaysAllow("shell");
        store.AlwaysAllow("write_file");
        var policy = new PermissionPolicy(store, () => PermissionMode.AskForChanges);
        var risks = new Dictionary<string, ToolRisk> { ["shell"] = ToolRisk.Unrestricted, ["write_file"] = ToolRisk.Write, ["altro"] = ToolRisk.Write };

        bool Approved(string tool, Exception? invalid = null) =>
            policy.IsAutoApproved(new FunctionCallContent("c1", tool) { Exception = invalid }, risks);

        Assert.IsFalse(Approved("shell"));
        Assert.IsTrue(Approved("write_file"));
        Assert.IsFalse(Approved("altro"));
        Assert.IsFalse(Approved("write_file", new ArgumentException("argomenti illeggibili")));
    }
}
