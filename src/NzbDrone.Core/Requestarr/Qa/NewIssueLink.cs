using System;

namespace Requestarr.Core.Qa
{
    // GitHub's page for a new issue with a report's details filled in, for a server that can't file reports itself: an
    // admin reads it over and submits it. The reporter isn't named, since they weren't told it would be public. No labels
    // either: GitHub answers "not found" to someone who may not set them.
    public static class NewIssueLink
    {
        // The link is part of the report's card, and Discord allows a message 4,000 characters in all.
        public const int MaxLength = 1500;

        private const int ShorterBy = 50;

        // What was typed is shortened until the link fits; the card has all of it.
        public static string For(BugReport report, string repository)
        {
            var typed = BugReportService.FieldLength;
            var link = Link(report, repository, typed);

            while (link.Length > MaxLength && typed > 0)
            {
                typed -= ShorterBy;
                link = Link(report, repository, typed);
            }

            return link;
        }

        private static string Link(BugReport report, string repository, int typed) =>
            $"https://github.com/{repository}/issues/new?title={Uri.EscapeDataString(QaText.IssueTitle(report))}&body={Uri.EscapeDataString(QaText.IssueDraft(report, typed))}";
    }
}
