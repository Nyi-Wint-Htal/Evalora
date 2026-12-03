using System.Text.RegularExpressions;
using Evalora.Models;
using Microsoft.EntityFrameworkCore;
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
public class ExamBrowserTests : IClassFixture<BrowserFixture>
{
    private readonly BrowserFixture _fx;

    public ExamBrowserTests(BrowserFixture fx) => _fx = fx;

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
        return await context.NewPageAsync();
    }

    private async Task StartAsync(IPage page, Guid publicId, string email)
    {
        var nav = await page.GotoAsync($"{_fx.App.BaseUrl}/Assessments/Start/{publicId}");
        if (await page.Locator("[name='Input.StudentName']").CountAsync() == 0)
            throw new Xunit.Sdk.XunitException($"Start page not usable: {nav?.Status} {page.Url}\n{(await page.ContentAsync())[..Math.Min(1500, (await page.ContentAsync()).Length)]}");
        await page.FillAsync("[name='Input.StudentName']", "Browser Student");
        await page.FillAsync("[name='Input.StudentEmail']", email);
        await page.RunAndWaitForNavigationAsync(() =>
            page.Locator("main form[method='post'] button[type='submit']").First.ClickAsync());
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("/Assessments/Take/"));
    }

    // Makes the card for a question visible (one-question-per-screen pages
    // hide the others) and returns it.
    private static async Task<ILocator> ShowQuestionAsync(IPage page, string type)
    {
        var card = page.Locator($"[data-question-type='{type}']");
        if (!await card.IsVisibleAsync())
        {
            var id = await card.GetAttributeAsync("data-question-id");
            await page.Locator($"[data-exam-goto-id='{id}']").First.ClickAsync();
        }
        await Assertions.Expect(card).ToBeVisibleAsync();
        return card;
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
        if (!await submit.IsVisibleAsync())
        {
            await page.Locator("[data-exam-goto='review']").First.ClickAsync();
        }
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
        if (!await submit.IsVisibleAsync())
        {
            await page.Locator("[data-exam-goto='review']").First.ClickAsync();
        }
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
        if (!await submit.IsVisibleAsync())
        {
            await page.Locator("[data-exam-goto='review']").First.ClickAsync();
        }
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
}
