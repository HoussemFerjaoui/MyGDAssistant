using System.Windows;
using System.Windows.Threading;

namespace GrimDawnCompanion.App;

// One question the companion asks the player, while it waits in the in-game panel.
internal sealed class OverlayQuestion
{
    public OverlayQuestion(string id, string caption, string text, MessageBoxButton buttons, MessageBoxResult usual)
    {
        Id = id;
        Caption = caption;
        Text = text;
        Buttons = buttons switch
        {
            MessageBoxButton.YesNo => [MessageBoxResult.Yes, MessageBoxResult.No],
            MessageBoxButton.OKCancel => [MessageBoxResult.OK, MessageBoxResult.Cancel],
            MessageBoxButton.YesNoCancel => [MessageBoxResult.Yes, MessageBoxResult.No, MessageBoxResult.Cancel],
            _ => [MessageBoxResult.OK]
        };
        // The answer that changes nothing: No, Cancel, or the only button.
        Cautious = Buttons.Count - 1;
        // Enter gives the default the question names. A question that names none gets the cautious answer:
        // inside a game Enter is pressed for other reasons, and it must never confirm a change by accident.
        var named = -1;
        for (var index = 0; index < Buttons.Count; index++) if (Buttons[index] == usual) named = index;
        Usual = named >= 0 ? named : Cautious;
    }

    public string Id { get; }
    public string Caption { get; }
    public string Text { get; }
    public IReadOnlyList<MessageBoxResult> Buttons { get; }
    public int Usual { get; }
    public int Cautious { get; }
    public MessageBoxResult? Answer { get; set; }
    // Keeps the window's code waiting at the question, as a message box does, while the window goes on working.
    public DispatcherFrame Frame { get; } = new();

    public static string Label(MessageBoxResult result) => result switch
    {
        MessageBoxResult.Yes => "Yes",
        MessageBoxResult.No => "No",
        MessageBoxResult.Cancel => "Cancel",
        _ => "OK"
    };
}

// What it means when a turn of the panel (ask the bridge what the player did, send the page) goes wrong.
internal static class OverlayTurns
{
    public const int QuestionPatienceMilliseconds = 3000;

    // A turn that was cut off because the companion is closing, or because this connection has ended, is
    // not a failure. Everything else is. That includes a command the game did not answer in time: it
    // arrives as a cancellation as well, of the command's own ten seconds, while the companion's own
    // token is still live, and it must not be mistaken for the companion closing.
    public static bool Failed(bool closing, bool connectionEnded) => !closing && !connectionEnded;

    // A question in the panel keeps the companion's window waiting. Behind a game that has stopped
    // answering it must not wait: a turn that has been running this long is taken as no answer. A game
    // that answers and shows the question may keep the player as long as they like.
    public static bool GiveUpQuestion(bool turnRunning, long runningForMilliseconds) => turnRunning && runningForMilliseconds > QuestionPatienceMilliseconds;
}

// Every message box of this program goes through here: inside this namespace the name MessageBox means
// this class, not System.Windows.MessageBox, so no call had to change.
//
// While the player is using the in-game panel, the question is shown there, with the same words and the
// same buttons, and the calling code waits for the answer exactly as it waits for a message box. At any
// other time it is the Windows message box it always was.
internal static class MessageBox
{
    // Set by the main window. Returns nothing when the question belongs on the desktop.
    internal static Func<string, string, MessageBoxButton, MessageBoxResult, MessageBoxResult?>? InGame { get; set; }

    public static MessageBoxResult Show(string text) => Ask(null, text, "", MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);
    public static MessageBoxResult Show(string text, string caption) => Ask(null, text, caption, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);
    public static MessageBoxResult Show(string text, string caption, MessageBoxButton buttons) => Ask(null, text, caption, buttons, MessageBoxImage.None, MessageBoxResult.None);
    public static MessageBoxResult Show(string text, string caption, MessageBoxButton buttons, MessageBoxImage image) => Ask(null, text, caption, buttons, image, MessageBoxResult.None);
    public static MessageBoxResult Show(string text, string caption, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult usual) => Ask(null, text, caption, buttons, image, usual);
    public static MessageBoxResult Show(Window owner, string text) => Ask(owner, text, "", MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);
    public static MessageBoxResult Show(Window owner, string text, string caption) => Ask(owner, text, caption, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);
    public static MessageBoxResult Show(Window owner, string text, string caption, MessageBoxButton buttons) => Ask(owner, text, caption, buttons, MessageBoxImage.None, MessageBoxResult.None);
    public static MessageBoxResult Show(Window owner, string text, string caption, MessageBoxButton buttons, MessageBoxImage image) => Ask(owner, text, caption, buttons, image, MessageBoxResult.None);
    public static MessageBoxResult Show(Window owner, string text, string caption, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult usual) => Ask(owner, text, caption, buttons, image, usual);

    private static MessageBoxResult Ask(Window? owner, string text, string caption, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult usual)
    {
        if (InGame?.Invoke(text, caption, buttons, usual) is { } answer) return answer;
        return owner is null ? System.Windows.MessageBox.Show(text, caption, buttons, image, usual)
            : System.Windows.MessageBox.Show(owner, text, caption, buttons, image, usual);
    }
}
