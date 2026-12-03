using System.Windows;
using Cadoryx.ViewModels;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

/// <summary>The section plane options: fill, opacity and pattern of the cut faces of every section plane. OK applies and closes.</summary>
public partial class SectionSettingsWindow : MetroWindow
{
    public SectionCapSettingsViewModel Editor {get;}

    public SectionSettingsWindow(SectionCapSettingsViewModel editor)
    {
        Editor=editor??throw new ArgumentNullException(nameof(editor));
        InitializeComponent();
        DataContext=editor;
    }

    /// <summary>Shows the options of the document's review over <paramref name="owner"/>.</summary>
    public static void Show(DocumentReviewViewModel review,Window? owner)=>
        new SectionSettingsWindow(new SectionCapSettingsViewModel(review)){Owner=owner}.ShowDialog();

    private void Ok_Click(object sender,RoutedEventArgs e){Editor.Apply();Close();}
    private void Close_Click(object sender,RoutedEventArgs e)=>Close();
}
