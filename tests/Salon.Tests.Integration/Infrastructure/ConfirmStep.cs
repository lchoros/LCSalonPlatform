using System.Net;
using System.Text.RegularExpressions;

namespace Salon.Tests.Integration.Infrastructure;

/// <summary>
/// A step that asks first (ADR 0092, ADR 0123), as the page renders it: a <c>&lt;details class="confirm"&gt;</c> whose
/// summary is the button that opens the question, and inside it the only form that posts, with the question and the
/// red button that really does it. <see cref="AnswerYesAsync"/> posts that form as a browser would after the second press.
/// </summary>
/// <param name="Summary">The words of the button that opens the question, screen-reader text included.</param>
/// <param name="Question">The question the step asks.</param>
/// <param name="Yes">The words of the button that does it.</param>
/// <param name="Action">Where the form inside posts to.</param>
/// <param name="Fields">The form's hidden fields, the anti-forgery token among them.</param>
public sealed partial record ConfirmStep(string Summary, string Question, string Yes, string Action, IReadOnlyDictionary<string, string> Fields)
{
    /// <summary>Every step with that test id in the page, in page order.</summary>
    public static IReadOnlyList<ConfirmStep> All(string html, string testId)
    {
        ArgumentNullException.ThrowIfNull(html);
        var steps = new List<ConfirmStep>();
        foreach (Match details in DetailsPattern().Matches(html))
        {
            if (details.Groups["testid"].Value != testId)
            {
                continue;
            }

            var inner = details.Groups["inner"].Value;
            var summary = SummaryPattern().Match(inner);
            summary.Success.ShouldBeTrue($"{testId}: the button that opens the question is the summary");
            var form = FormPattern().Match(inner);
            form.Success.ShouldBeTrue($"{testId}: the form that posts is inside the question");
            FormPattern().Count(inner).ShouldBe(1, $"{testId}: one form inside the question");
            var postsTo = $"action=\"{form.Groups["action"].Value}\"";
            html.Split(postsTo).Length.ShouldBe(2, $"{testId}: the form inside the question is the only one that posts to {postsTo}");
            var question = QuestionPattern().Match(form.Groups["body"].Value);
            question.Success.ShouldBeTrue($"{testId}: the question is said in words");
            var yes = ButtonPattern().Match(form.Groups["body"].Value);
            yes.Success.ShouldBeTrue($"{testId}: the button that does it is inside the question");
            yes.Groups["class"].Value.ShouldContain("btn-danger", Case.Sensitive, $"{testId}: the button that does it is the red one");

            var fields = new Dictionary<string, string>();
            foreach (Match input in InputPattern().Matches(form.Groups["body"].Value))
            {
                var name = NamePattern().Match(input.Value);
                var value = ValuePattern().Match(input.Value);
                if (name.Success)
                {
                    fields[WebUtility.HtmlDecode(name.Groups[1].Value)] = value.Success ? WebUtility.HtmlDecode(value.Groups[1].Value) : string.Empty;
                }
            }

            steps.Add(new ConfirmStep(
                Text(summary.Groups["text"].Value),
                Text(question.Groups["text"].Value),
                Text(yes.Groups["text"].Value),
                WebUtility.HtmlDecode(form.Groups["action"].Value),
                fields));
        }

        return steps;
    }

    /// <summary>The first step with that test id; fails when the page has none (the action would be one tap).</summary>
    public static ConfirmStep Find(string html, string testId)
    {
        var steps = All(html, testId);
        steps.ShouldNotBeEmpty($"no <details class=\"confirm\" data-testid=\"{testId}\">: the action does not ask first");
        return steps[0];
    }

    /// <summary>Posts the form inside the question, hidden fields and token included, as the red button would.</summary>
    public Task<HttpResponseMessage> AnswerYesAsync(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsync(new Uri(Action, UriKind.Relative), new FormUrlEncodedContent(Fields));
    }

    private static string Text(string html)
        => Whitespace().Replace(WebUtility.HtmlDecode(Tags().Replace(html, string.Empty)), " ").Trim();

    [GeneratedRegex("<details class=\"confirm(?: [^\"]*)?\" data-testid=\"(?<testid>[^\"]+)\">(?<inner>.*?)</details>", RegexOptions.Singleline)]
    private static partial Regex DetailsPattern();

    [GeneratedRegex("<summary[^>]*>(?<text>.*?)</summary>", RegexOptions.Singleline)]
    private static partial Regex SummaryPattern();

    [GeneratedRegex("<form method=\"post\"[^>]* action=\"(?<action>[^\"]+)\"[^>]*>(?<body>.*?)</form>", RegexOptions.Singleline)]
    private static partial Regex FormPattern();

    [GeneratedRegex("<p[^>]*>(?<text>.*?)</p>", RegexOptions.Singleline)]
    private static partial Regex QuestionPattern();

    [GeneratedRegex("<button type=\"submit\" class=\"(?<class>[^\"]*)\"[^>]*>(?<text>.*?)</button>", RegexOptions.Singleline)]
    private static partial Regex ButtonPattern();

    [GeneratedRegex("<input[^>]*>")]
    private static partial Regex InputPattern();

    [GeneratedRegex("name=\"([^\"]*)\"")]
    private static partial Regex NamePattern();

    [GeneratedRegex("value=\"([^\"]*)\"")]
    private static partial Regex ValuePattern();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex("\\s+")]
    private static partial Regex Whitespace();
}