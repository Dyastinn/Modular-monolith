namespace Yasda.Web.Services;

public sealed record Question(string Title, string? Text, string YesLabel, TaskCompletionSource<bool> Answer);

// Asks before a change is made: await Dialogs.Confirm(...) is true when the person said yes. DialogHost draws the question
// as a popup; nothing else on the page can be used until it is answered.
public sealed class Dialogs
{
    public Question? Asking { get; private set; }
    public event Action? Changed;

    public Task<bool> Confirm(string title, string? text = null, string yesLabel = "Yes")
    {
        Asking?.Answer.TrySetResult(false);   // a second question replaces the first, which counts as a no
        Asking = new Question(title, text, yesLabel, new TaskCompletionSource<bool>());
        Changed?.Invoke();
        return Asking.Answer.Task;
    }

    public void Answer(bool yes)
    {
        var question = Asking;
        Asking = null;
        question?.Answer.TrySetResult(yes);
        Changed?.Invoke();
    }
}
