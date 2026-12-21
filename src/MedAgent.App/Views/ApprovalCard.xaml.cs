using System.Windows.Input;
using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MedAgent.App.Views;

/// <summary>La richiesta di un permesso (FR-022, FR-318, FR-255). I pulsanti facoltativi si vedono solo se chi la mostra dà il comando.</summary>
public sealed partial class ApprovalCard : UserControl
{
    /// <summary>Chi chiede: «La chat chiede il permesso di:». Viene dalle risorse, con l'x:Uid di chi mostra la scheda.</summary>
    public static readonly DependencyProperty HeadingProperty = DependencyProperty.Register(
        nameof(Heading), typeof(string), typeof(ApprovalCard), new PropertyMetadata(""));

    public ApprovalCard() => InitializeComponent();

    public string Heading
    {
        get => (string)GetValue(HeadingProperty);
        set => SetValue(HeadingProperty, value);
    }

    public ApprovalViewModel? Approval { get; set => Set(ref field, value); }

    public ICommand? AllowCommand { get; set => Set(ref field, value); }

    public ICommand? DenyCommand { get; set => Set(ref field, value); }

    /// <summary>"Consenti sempre": solo nella chat, e non per ogni azione.</summary>
    public ICommand? AlwaysCommand { get; set => Set(ref field, value); }

    /// <summary>Porta alla pagina da cui viene la richiesta.</summary>
    public ICommand? ShowCommand { get; set => Set(ref field, value); }

    public ICommand? StopCommand { get; set => Set(ref field, value); }

    private bool CanAlways => AlwaysCommand is not null && Approval is { CanAlwaysAllow: true };

    private bool CanShow => ShowCommand is not null;

    private bool CanStop => StopCommand is not null;

    private void Set<T>(ref T? field, T? value)
        where T : class
    {
        if (!ReferenceEquals(field, value))
        {
            // I dati di una richiesta non cambiano: si rileggono tutti quando cambia la richiesta.
            field = value;
            Bindings.Update();
        }
    }
}
