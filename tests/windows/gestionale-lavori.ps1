# gestionale-lavori.ps1: costruisce un gestionale inventato, con pazienti inventati, come programma a sé
# (GestionaleDiProva.exe), per provare i lavori che usano mouse e tastiera su un programma locale.
# Si cerca un paziente, si apre la scheda, si scrive un esame; «Salva» e «Firma e invia» scrivono una
# riga in un file di testo, così la prova vede che cosa è successo davvero.
#
#     powershell -File tests\windows\gestionale-lavori.ps1 -OutFile <GestionaleDiProva.exe>
#     GestionaleDiProva.exe <registro.txt>
param([Parameter(Mandatory = $true)][string]$OutFile)
$ErrorActionPreference = 'Stop'
$code = @'
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

static class Programma
{
    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.Run(new Gestionale(args.Length > 0 ? args[0] : "registro.txt"));
    }
}

class Gestionale : Form
{
    static readonly string[][] Pazienti =
    {
        new[] { "BIANCHI ANNA", "05/01/1972" },
        new[] { "ROSSI MARIO", "12/03/1960" },
        new[] { "ROSSI MARIO", "27/08/1985" },
        new[] { "VERDI LUCA", "30/11/1990" },
    };

    readonly string registro;
    readonly TextBox cerca = new TextBox { Left = 120, Top = 40, Width = 200 };
    readonly ListBox elenco = new ListBox { Left = 20, Top = 80, Width = 400, Height = 100, AccessibleName = "Pazienti trovati" };
    readonly GroupBox scheda = new GroupBox { Left = 20, Top = 190, Width = 520, Height = 210, Visible = false };
    readonly ComboBox esame = new ComboBox { Left = 120, Top = 30, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TextBox data = new TextBox { Left = 120, Top = 62, Width = 200 };
    readonly TextBox valore = new TextBox { Left = 120, Top = 94, Width = 200 };
    readonly Label stato = new Label { Left = 20, Top = 410, Width = 520, Height = 24 };
    string paziente = "";

    public Gestionale(string registro)
    {
        this.registro = registro;
        Text = "Gestionale di prova";
        ClientSize = new Size(560, 440);
        StartPosition = FormStartPosition.CenterScreen;
        var avvia = new Button { Text = "Cerca", Left = 330, Top = 38, Width = 90 };
        avvia.Click += delegate { Cerca(); };
        elenco.DoubleClick += delegate { Apri(); };
        var salva = new Button { Text = "Salva", Left = 120, Top = 150, Width = 120, Height = 32 };
        var firma = new Button { Text = "Firma e invia", Left = 250, Top = 150, Width = 120, Height = 32 };
        salva.Click += delegate { Scrivi("salvato"); };
        firma.Click += delegate { Scrivi("inviato"); };
        esame.Items.AddRange(new object[] { "Creatinina", "Emoglobina", "Glicemia", "Potassio" });
        Controls.AddRange(new Control[] { Etichetta("Cognome", 20, 43), cerca, avvia, elenco, scheda, stato });
        scheda.Controls.AddRange(new Control[] { Etichetta("Esame", 15, 33), esame, Etichetta("Data", 15, 65), data, Etichetta("Valore", 15, 97), valore, salva, firma });
        AcceptButton = avvia;
    }

    static Label Etichetta(string testo, int x, int y) { return new Label { Text = testo, Left = x, Top = y, Width = 95 }; }

    void Cerca()
    {
        elenco.Items.Clear();
        scheda.Visible = false;
        foreach (var p in Pazienti)
            if (cerca.Text.Trim().Length > 0 && p[0].IndexOf(cerca.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0) elenco.Items.Add(p[0] + "  nato il " + p[1]);
        stato.Text = elenco.Items.Count == 0 ? "Nessun paziente trovato" : elenco.Items.Count + " trovati: doppio clic per aprire la scheda";
    }

    void Apri()
    {
        if (elenco.SelectedItem == null) return;
        paziente = elenco.SelectedItem.ToString();
        scheda.Text = "Scheda di " + paziente;
        scheda.Visible = true;
        stato.Text = "Scheda aperta";
    }

    void Scrivi(string che)
    {
        if (esame.SelectedItem == null || valore.Text.Trim().Length == 0) { stato.Text = "Mancano esame o valore"; return; }
        File.AppendAllText(registro, che + " | " + paziente + " | " + esame.SelectedItem + " | " + data.Text + " | " + valore.Text + Environment.NewLine);
        stato.Text = "Esame " + che + ": " + esame.SelectedItem + " " + valore.Text;
    }
}
'@
if (Test-Path $OutFile) { Remove-Item -Force $OutFile }
Add-Type -TypeDefinition $code -ReferencedAssemblies System.Windows.Forms, System.Drawing -OutputAssembly $OutFile -OutputType WindowsApplication
