using System.Windows.Controls;
using System.Windows.Input;

namespace Cypher.Win.Views;

/// <summary>General. View glue only: an opened list takes the keyboard (Mac: the list's onAppear focus).</summary>
public partial class GeneralPane : UserControl
{
    public GeneralPane()
    {
        InitializeComponent();
        // Type straight away to narrow the languages; arrows work in the microphone list at once.
        LanguagesPopup.Opened += (_, _) => Keyboard.Focus(LanguageSearch);
        MicrophonesPopup.Opened += (_, _) => Keyboard.Focus(MicrophoneList);
        // Escape closes an open list without a change. StaysOpen=False popups do not close on Escape by themselves.
        LanguagesPopup.KeyDown += CloseOnEscape;
        MicrophonesPopup.KeyDown += CloseOnEscape;
    }

    private void CloseOnEscape(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not Cypher.Logic.Views.GeneralViewModel model) return;
        model.CloseLists.Execute(null);
        e.Handled = true;
    }
}
