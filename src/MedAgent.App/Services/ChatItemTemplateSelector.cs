using MedAgent.Core.Agents;
using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace MedAgent.App.Services;

/// <summary>Sceglie l'aspetto di una voce della chat secondo quello che è (FR-101).</summary>
public sealed partial class ChatItemTemplateSelector : DataTemplateSelector
{
    public DataTemplate? UserTemplate { get; set; }

    public DataTemplate? AssistantTemplate { get; set; }

    public DataTemplate? ReasoningTemplate { get; set; }

    public DataTemplate? ToolTemplate { get; set; }

    public DataTemplate? NoticeTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => (item as ChatItemViewModel)?.Kind switch
    {
        ChatItemKind.User => UserTemplate,
        ChatItemKind.Reasoning => ReasoningTemplate,
        ChatItemKind.Tool => ToolTemplate,
        ChatItemKind.Notice => NoticeTemplate,
        _ => AssistantTemplate,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

/// <summary>La gravità di un avviso dell'agente come gravità di una barra informativa.</summary>
public sealed partial class NoticeSeverityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value switch
    {
        NoticeKind.Error => InfoBarSeverity.Error,
        NoticeKind.Warning => InfoBarSeverity.Warning,
        _ => InfoBarSeverity.Informational,
    };

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
