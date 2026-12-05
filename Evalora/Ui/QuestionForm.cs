using Microsoft.AspNetCore.Mvc.Rendering;

namespace Evalora.Ui;

// Shared shape of the question Create and Edit forms, so both pages render
// the same _QuestionForm partial with identical field names.
public interface IQuestionInput
{
    int SubjectId { get; }
    int LevelId { get; }
    string Text { get; }
    string QuestionType { get; }
    bool IsActive { get; }
    List<string> OptionTexts { get; }
    int? CorrectOptionIndex { get; }
    List<int> CorrectOptionIndices { get; }
    List<string> AcceptedAnswers { get; }
    List<string> MatchingLeftItems { get; }
    List<string> MatchingRightItems { get; }
    List<string> MatchingExtraItems { get; }
    List<string> OrderingItems { get; }
    string? ShortAnswerGuide { get; }
}

public interface IQuestionForm
{
    IQuestionInput Input { get; }
    List<SelectListItem> Subjects { get; }
    List<SelectListItem> Levels { get; }
}
