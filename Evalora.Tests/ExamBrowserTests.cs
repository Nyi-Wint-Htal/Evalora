using System.Text.RegularExpressions;
using Evalora.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Playwright;

namespace Evalora.Tests;

// Runs the real app on Kestrel so a real browser can exercise the exam page
// JavaScript: autosave, restore, navigation, submit confirmation, automatic
// submission on timeout and duplicate-submit protection.
public sealed class BrowserFactory : EvaloraFactory
{
    public string BaseUrl { get; private set; } = string.Empty;

    public BrowserFactory()
    {
        UseKestrel(0);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        // Outside Development the precompressed .gz/.br copies of static
        // files are only found through the static web assets manifest
        // (a published app has them in wwwroot). Browsers ask for them.
        builder.UseStaticWebAssets();
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        StartServer();
        // Chromium accepts Secure cookies on http://localhost.
        var address = new UriBuilder(ClientOptions.BaseAddress) { Host = "localhost" };
        BaseUrl = address.Uri.ToString().TrimEnd('/');
    }
}

public sealed class BrowserFixture : IAsyncLifetime
{
    public BrowserFactory App { get; } = new();
    public IPlaywright Playwright { get; private set; } = null!;
    public IBrowser Browser { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await App.InitializeAsync();
        Playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        var executable = Environment.GetEnvironmentVariable("EVALORA_CHROMIUM");
        Browser = await Playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            ExecutablePath = string.IsNullOrWhiteSpace(executable) ? null : executable
        });
    }

    public async Task DisposeAsync()
    {
        await Browser.DisposeAsync();
        Playwright.Dispose();
        await App.DisposeAsync();
    }
}

[Trait("Category", "Browser")]
public class ExamBrowserTests : IClassFixture<BrowserFixture>, IAsyncLifetime
{
    private readonly BrowserFixture _fx;
    private readonly List<string> _pageErrors = new();

    public ExamBrowserTests(BrowserFixture fx) => _fx = fx;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        Assert.Empty(_pageErrors);
        return Task.CompletedTask;
    }

    private async Task<IPage> NewPageAsync(int width = 1280, int height = 900)
    {
        var context = await _fx.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = height },
            // The app runs with production cookie rules (Secure, Always).
            // Behave like Render's TLS-terminating proxy, which tells the
            // app the original request was HTTPS.
            ExtraHTTPHeaders = new Dictionary<string, string> { ["X-Forwarded-Proto"] = "https" }
        });
        var page = await context.NewPageAsync();
        // Any script error on the page fails the test.
        page.PageError += (_, error) => _pageErrors.Add(error);
        return page;
    }

    private async Task StartAsync(IPage page, Guid publicId, string email)
    {
        var nav = await page.GotoAsync($"{_fx.App.BaseUrl}/Assessments/Start/{publicId}");
        if (await page.Locator("[name='Input.StudentName']").CountAsync() == 0)
            throw new Xunit.Sdk.XunitException($"Start page not usable: {nav?.Status} {page.Url}\n{(await page.ContentAsync())[..Math.Min(1500, (await page.ContentAsync()).Length)]}");
        await page.FillAsync("[name='Input.StudentName']", "Browser Student");
        await page.FillAsync("[name='Input.StudentEmail']", email);
        await page.FillAsync("[name='Input.ClassCode']", StudentFlow.ClassCodes[publicId]);
        await page.RunAndWaitForNavigationAsync(() =>
            page.Locator("main form[method='post'] button[type='submit']").First.ClickAsync());
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("/Assessments/Take/"));
    }

    // Returns the card for a question, jumping to it with the question map
    // if it is not visible.
    private static async Task<ILocator> ShowQuestionAsync(IPage page, string type)
    {
        var card = page.Locator($"[data-question-type='{type}']");
        if (!await card.IsVisibleAsync())
        {
            var id = await card.GetAttributeAsync("data-question-id");
            await page.Locator($"[data-exam-goto-id='{id}']:visible").First.ClickAsync();
        }
        await Assertions.Expect(card).ToBeVisibleAsync();
        return card;
    }

    // Makes sure the finish line (where the submit button is) is available.
    // On a phone the "Review & submit" button sits in the question sheet.
    private static async Task GoToReviewAsync(IPage page)
    {
        if (await page.Locator("#submitButton").IsVisibleAsync()) return;
        var review = page.Locator("[data-exam-goto='review']");
        if (!await review.IsVisibleAsync()) await page.Locator("[data-exam-sheet]").ClickAsync();
        await review.ClickAsync();
        await Assertions.Expect(page.Locator("#submitButton")).ToBeVisibleAsync();
    }

    private static async Task AnswerAllCorrectlyAsync(IPage page)
    {
        var mc = await ShowQuestionAsync(page, "MultipleChoice");
        await mc.Locator(".single-answer[value='4']").CheckAsync();

        var ms = await ShowQuestionAsync(page, "MultipleSelect");
        await ms.Locator(".multi-answer[value='2']").CheckAsync();
        await ms.Locator(".multi-answer[value='3']").CheckAsync();

        var tf = await ShowQuestionAsync(page, "TrueFalse");
        await tf.Locator(".single-answer[value='True']").CheckAsync();

        var fill = await ShowQuestionAsync(page, "FillInTheBlank");
        await fill.Locator(".single-text-answer").FillAsync("Paris");

        var match = await ShowQuestionAsync(page, "Matching");
        await match.Locator(".matching-row[data-left='Japan'] .matching-answer").SelectOptionAsync("Tokyo");
        await match.Locator(".matching-row[data-left='Thailand'] .matching-answer").SelectOptionAsync("Bangkok");

        var order = await ShowQuestionAsync(page, "SentenceOrdering");
        await order.Locator(".ordering-row[data-item='one'] .ordering-position").SelectOptionAsync("1");
        await order.Locator(".ordering-row[data-item='two'] .ordering-position").SelectOptionAsync("2");
        await order.Locator(".ordering-row[data-item='three'] .ordering-position").SelectOptionAsync("3");
    }

    // Submits through the confirmation step, whether it is the browser's
    // confirm() or the in-page dialog.
    private static async Task SubmitWithConfirmationAsync(IPage page)
    {
        page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        var submit = page.Locator("#submitButton");
        await GoToReviewAsync(page);
        await submit.ClickAsync();
        var confirm = page.Locator("#exam-confirm-submit");
        if (await confirm.CountAsync() > 0)
        {
            await Assertions.Expect(confirm).ToBeVisibleAsync();
            await confirm.ClickAsync();
        }
        await page.WaitForURLAsync(new Regex("/Assessments/Results/"), new PageWaitForURLOptions { Timeout = 20000 });
    }

    private async Task<TestAttempt> AttemptForAsync(string email)
    {
        await using var db = _fx.App.CreateDbContext();
        return await db.TestAttempts.AsNoTracking().SingleAsync(a => a.StudentEmail == email);
    }

    private static async Task WaitForAutosaveAsync(IPage page)
    {
        // Autosave fires 1.2 s after the last change; wait for that request.
        var response = await page.WaitForResponseAsync(
            r => r.Url.Contains("handler=SaveProgress") && r.Request.Method == "POST",
            new PageWaitForResponseOptions { Timeout = 15000 });
        Assert.True(response.Ok, $"Autosave returned {response.Status}");
    }

    [Fact]
    public async Task Autosave_persists_every_format_and_answers_are_restored_after_reload()
    {
        var seeded = await _fx.App.SeedMixedAssessmentAsync();
        var page = await NewPageAsync();
        await StartAsync(page, seeded.PublicId, "autosave@example.test");

        var saved = WaitForAutosaveAsync(page);
        await AnswerAllCorrectlyAsync(page);
        await saved;
        // Let a save triggered by the very last change finish too.
        await page.WaitForTimeoutAsync(2500);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        await page.ReloadAsync();

        Assert.True(await page.Locator("[data-question-type='MultipleChoice'] .single-answer[value='4']").IsCheckedAsync());
        Assert.True(await page.Locator("[data-question-type='MultipleSelect'] .multi-answer[value='2']").IsCheckedAsync());
        Assert.True(await page.Locator("[data-question-type='MultipleSelect'] .multi-answer[value='3']").IsCheckedAsync());
        Assert.False(await page.Locator("[data-question-type='MultipleSelect'] .multi-answer[value='1']").IsCheckedAsync());
        Assert.True(await page.Locator("[data-question-type='TrueFalse'] .single-answer[value='True']").IsCheckedAsync());
        Assert.Equal("Paris", await page.Locator("[data-question-type='FillInTheBlank'] .single-text-answer").InputValueAsync());
        Assert.Equal("Tokyo", await page.Locator(".matching-row[data-left='Japan'] .matching-answer").InputValueAsync());
        Assert.Equal("3", await page.Locator(".ordering-row[data-item='three'] .ordering-position").InputValueAsync());
    }

    [Fact]
    public async Task Submitting_requires_confirmation_and_scores_every_format()
    {
        var seeded = await _fx.App.SeedMixedAssessmentAsync();
        var page = await NewPageAsync();
        await StartAsync(page, seeded.PublicId, "submit@example.test");
        await AnswerAllCorrectlyAsync(page);

        await SubmitWithConfirmationAsync(page);

        var attempt = await AttemptForAsync("submit@example.test");
        Assert.True(attempt.IsCompleted);
        Assert.Equal(6m, attempt.MaxScore);
        Assert.Equal(6m, attempt.Score);
    }

    [Fact]
    public async Task Cancelling_the_confirmation_keeps_the_attempt_open()
    {
        var seeded = await _fx.App.SeedMixedAssessmentAsync();
        var page = await NewPageAsync();
        await StartAsync(page, seeded.PublicId, "cancel@example.test");

        page.Dialog += async (_, dialog) => await dialog.DismissAsync();
        var submit = page.Locator("#submitButton");
        await GoToReviewAsync(page);
        await submit.ClickAsync();
        var cancel = page.Locator("#exam-confirm-cancel");
        if (await cancel.CountAsync() > 0)
        {
            await Assertions.Expect(cancel).ToBeVisibleAsync();
            await cancel.ClickAsync();
        }
        await page.WaitForTimeoutAsync(1000);

        Assert.Contains("/Assessments/Take/", page.Url);
        Assert.True(await submit.IsEnabledAsync());
        Assert.False((await AttemptForAsync("cancel@example.test")).IsCompleted);
    }

    [Fact]
    public async Task Timer_expiry_submits_automatically_without_asking()
    {
        var seeded = await _fx.App.SeedMixedAssessmentAsync(timeLimitMinutes: 10);
        var page = await NewPageAsync();
        var dialogs = 0;
        page.Dialog += async (_, dialog) => { dialogs++; await dialog.DismissAsync(); };
        await StartAsync(page, seeded.PublicId, "timeout@example.test");

        var mc = await ShowQuestionAsync(page, "MultipleChoice");
        var saved = WaitForAutosaveAsync(page);
        await mc.Locator(".single-answer[value='4']").CheckAsync();
        await saved;

        // Move the server-side deadline close, then reload so the page's
        // timer counts down to it.
        await using (var db = _fx.App.CreateDbContext())
        {
            var attempt = await db.TestAttempts.SingleAsync(a => a.StudentEmail == "timeout@example.test");
            attempt.DeadlineAt = DateTime.UtcNow.AddSeconds(6);
            await db.SaveChangesAsync();
        }
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#timerDisplay")).ToBeVisibleAsync();

        await page.WaitForURLAsync(new Regex("/Assessments/Results/"), new PageWaitForURLOptions { Timeout = 30000 });

        Assert.Equal(0, dialogs);
        Assert.Equal(0, await page.Locator("dialog[open]").CountAsync());
        var completed = await AttemptForAsync("timeout@example.test");
        Assert.True(completed.IsCompleted);
        Assert.True(completed.Score >= 1m, "The autosaved answer should be scored.");
    }

    [Fact]
    public async Task Submit_button_is_disabled_after_confirming_so_it_cannot_post_twice()
    {
        var seeded = await _fx.App.SeedMixedAssessmentAsync();
        var page = await NewPageAsync();
        await StartAsync(page, seeded.PublicId, "double@example.test");

        var posts = 0;
        page.Request += (_, request) =>
        {
            if (request.Method == "POST" && request.Url.Contains("handler=Submit")) posts++;
        };

        // Hold the submit response so the first request is still in flight
        // when the page tries to submit again.
        await page.RouteAsync(url => url.Contains("handler=Submit"), async route =>
        {
            await Task.Delay(1500);
            await route.ContinueAsync();
        });

        // Once the first submission is under way, try to submit again by
        // clicking the button and by calling requestSubmit().
        bool? disabledAfterSubmit = null;
        await page.ExposeFunctionAsync("__evaloraReport", (bool disabled) => { disabledAfterSubmit = disabled; });
        await page.EvaluateAsync(@"() => {
            const form = document.getElementById('assessmentForm');
            const button = document.getElementById('submitButton');
            let tried = false;
            form.addEventListener('submit', e => {
                if (e.defaultPrevented || tried) return;
                tried = true;
                setTimeout(() => {
                    window.__evaloraReport(button.disabled);
                    button.click();
                    form.requestSubmit();
                }, 300);
            });
        }");

        page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        var submit = page.Locator("#submitButton");
        await GoToReviewAsync(page);
        await submit.ClickAsync();
        var confirm = page.Locator("#exam-confirm-submit");
        if (await confirm.IsVisibleAsync()) await confirm.ClickAsync();

        await page.WaitForURLAsync(new Regex("/Assessments/Results/"), new PageWaitForURLOptions { Timeout = 20000 });
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        Assert.True(disabledAfterSubmit, "Submit button should be disabled once the submission is sent.");
        Assert.Equal(1, posts);
    }

    [Fact]
    public async Task Exam_page_and_autosave_responses_never_contain_answer_keys()
    {
        var seeded = await _fx.App.SeedMixedAssessmentAsync();
        var page = await NewPageAsync();
        var bodies = new List<string>();
        page.Response += async (_, response) =>
        {
            if (response.Url.Contains("handler=SaveProgress"))
            {
                try { bodies.Add(await response.TextAsync()); } catch (PlaywrightException) { }
            }
        };
        await StartAsync(page, seeded.PublicId, "keys@example.test");

        var html = await page.ContentAsync();
        // "Paris" is only ever an answer key; it is not an option on screen.
        Assert.DoesNotContain("Paris", html);
        Assert.DoesNotContain("AnswerKey", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("acceptedAnswer", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("isCorrect", html, StringComparison.OrdinalIgnoreCase);

        var mc = await ShowQuestionAsync(page, "MultipleChoice");
        var saved = WaitForAutosaveAsync(page);
        await mc.Locator(".single-answer[value='3']").CheckAsync();
        await saved;
        await page.WaitForTimeoutAsync(300);

        Assert.All(bodies, body =>
        {
            Assert.DoesNotContain("Paris", body);
            Assert.DoesNotContain("\"4\"", body);
        });
    }

    [Fact]
    public async Task Shows_every_question_in_one_flow_and_the_map_tracks_progress()
    {
        var seeded = await _fx.App.SeedMixedAssessmentAsync();
        var page = await NewPageAsync();
        await StartAsync(page, seeded.PublicId, "flow@example.test");

        // Continuous flow: every question and the finish line are on the page.
        var cards = page.Locator("[data-question-id]");
        Assert.Equal(6, await cards.CountAsync());
        Assert.Equal(6, await page.Locator("[data-question-id]:visible").CountAsync());
        await Assertions.Expect(page.Locator("#submitButton")).ToBeVisibleAsync();
        Assert.Equal(0, await page.Locator("[data-exam-next], [data-exam-prev]").CountAsync());

        var map = page.Locator(".ev-qbtn");
        var first = map.Nth(0);
        await Assertions.Expect(first).ToHaveAttributeAsync("aria-current", "step");
        await Assertions.Expect(first).ToHaveAttributeAsync("data-state", "empty");

        // Answer the first question; the map and card show it as answered
        // (never whether it is correct).
        var firstCard = cards.Nth(0);
        var type = await firstCard.GetAttributeAsync("data-question-type");
        if (type is "MultipleChoice" or "MultipleSelect" or "TrueFalse")
            await firstCard.Locator("input").First.CheckAsync();
        else if (type == "FillInTheBlank")
            await firstCard.Locator(".single-text-answer").FillAsync("something");
        else
            await firstCard.Locator("select").First.SelectOptionAsync(new SelectOptionValue { Index = 1 });
        var expected = type is "Matching" or "SentenceOrdering" ? "partial" : "done";
        await Assertions.Expect(first).ToHaveAttributeAsync("data-state", expected);
        await Assertions.Expect(firstCard.Locator("[data-q-state]")).ToHaveAttributeAsync("data-state", expected);

        // Jumping with the map scrolls to that question and focuses its heading.
        await map.Nth(4).ClickAsync();
        var fifth = cards.Nth(4);
        await Assertions.Expect(fifth).ToBeInViewportAsync();
        await Assertions.Expect(fifth.Locator("h2.ev-q-text")).ToBeFocusedAsync();
        await Assertions.Expect(map.Nth(4)).ToHaveAttributeAsync("aria-current", "step");
        Assert.True(await firstCard.IsVisibleAsync());

        // "Next unanswered" moves on to the next question that still needs an answer.
        await page.Locator("[data-exam-next-unanswered]").ClickAsync();
        await Assertions.Expect(map.Nth(5)).ToHaveAttributeAsync("aria-current", "step");
        await Assertions.Expect(cards.Nth(5)).ToBeInViewportAsync();

        // The finish line lists what is still unanswered, with jump links.
        await page.Locator("[data-exam-goto='review']").ClickAsync();
        await Assertions.Expect(page.Locator("#submitButton")).ToBeInViewportAsync();
        var jumps = page.Locator("[data-review-list] li");
        await Assertions.Expect(jumps).ToHaveCountAsync(expected == "done" ? 5 : 6);
        await page.Locator("[data-review-list] button").Last.ClickAsync();
        await Assertions.Expect(cards.Nth(5)).ToBeInViewportAsync();
    }

    [Theory]
    [InlineData(375)]
    [InlineData(1366)]
    public async Task Timer_stays_visible_while_the_page_scrolls(int width)
    {
        var seeded = await _fx.App.SeedMixedAssessmentAsync();
        var page = await NewPageAsync(width, 640);
        await StartAsync(page, seeded.PublicId, $"timer{width}@example.test");

        await GoToReviewAsync(page);
        await page.EvaluateAsync("() => window.scrollTo(0, document.body.scrollHeight)");
        await page.WaitForTimeoutAsync(200);

        var timer = page.Locator("#timerDisplay");
        await Assertions.Expect(timer).ToBeInViewportAsync();
        await Assertions.Expect(timer).ToHaveTextAsync(new Regex(@"^\d{2}:\d{2}(:\d{2})?$"));
        await Assertions.Expect(page.Locator("#saveStatus")).ToBeInViewportAsync();
    }

    [Fact]
    public async Task On_a_phone_the_question_map_opens_as_a_sheet()
    {
        var seeded = await _fx.App.SeedMixedAssessmentAsync();
        var page = await NewPageAsync(390, 844);
        await StartAsync(page, seeded.PublicId, "sheet@example.test");

        // No bottom bar: the map stays off screen until the header button opens it.
        var navigator = page.Locator("#exam-navigator");
        var mapButton = page.Locator("[data-exam-sheet]");
        await Assertions.Expect(navigator).Not.ToBeInViewportAsync();
        await Assertions.Expect(mapButton).ToBeInViewportAsync();
        await Assertions.Expect(mapButton).ToContainTextAsync("0/6");

        await mapButton.ClickAsync();
        await Assertions.Expect(mapButton).ToHaveAttributeAsync("aria-expanded", "true");
        await Assertions.Expect(navigator).ToBeInViewportAsync();
        await page.Locator(".ev-qbtn").Nth(3).ClickAsync();

        await Assertions.Expect(mapButton).ToHaveAttributeAsync("aria-expanded", "false");
        await Assertions.Expect(page.Locator(".ev-qbtn").Nth(3)).ToHaveAttributeAsync("aria-current", "step");
        var target = page.Locator("[data-step='3']");
        await Assertions.Expect(target).ToBeInViewportAsync();

        // The question lands below the sticky header, not underneath it.
        var headerBottom = await page.EvaluateAsync<double>("() => document.querySelector('.ev-student-head').getBoundingClientRect().bottom");
        var cardTop = await page.EvaluateAsync<double>("() => document.querySelector(\"[data-step='3']\").getBoundingClientRect().top");
        Assert.True(cardTop >= headerBottom - 1, $"Question top {cardTop} is under the header ({headerBottom})");

        // Escape closes the sheet again.
        await mapButton.ClickAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(mapButton).ToHaveAttributeAsync("aria-expanded", "false");
        await Assertions.Expect(mapButton).ToBeFocusedAsync();

        // No horizontal scrolling on a phone.
        var overflow = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
        Assert.True(overflow <= 0, $"Page overflows horizontally by {overflow}px");
    }

    [Fact]
    public async Task Without_javascript_every_question_and_the_submit_button_are_shown()
    {
        var seeded = await _fx.App.SeedMixedAssessmentAsync();
        var context = await _fx.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            JavaScriptEnabled = false,
            ExtraHTTPHeaders = new Dictionary<string, string> { ["X-Forwarded-Proto"] = "https" }
        });
        var page = await context.NewPageAsync();
        await StartAsync(page, seeded.PublicId, "nojs@example.test");

        Assert.Equal(6, await page.Locator("[data-question-id]:visible").CountAsync());
        await Assertions.Expect(page.Locator("#submitButton")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#exam-navigator")).ToBeHiddenAsync();
    }
}
