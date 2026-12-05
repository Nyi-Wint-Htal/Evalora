namespace Evalora.Ui;

/// <summary>Option letters: A–Z, then AA, AB… so any number of options stays labelled.</summary>
public static class QuestionLetters
{
    public static string Of(int index)
    {
        var s = "";
        for (var n = index; n >= 0; n = n / 26 - 1)
            s = (char)('A' + n % 26) + s;
        return s;
    }
}
