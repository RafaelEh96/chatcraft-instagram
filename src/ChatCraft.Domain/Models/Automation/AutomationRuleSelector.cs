using System.Text.RegularExpressions;

namespace ChatCraft.Domain.Models.Automation;

public static class AutomationRuleSelector
{
    public static AutomationRule? Select(IEnumerable<AutomationRule> rules, Guid accountId, string mediaId, string commentText)
    {
        var text = KeywordNormalizer.Normalize(commentText);
        return rules.Where(x => x.AccountId == accountId)
            .GroupBy(x => x.Id)
            .Select(x => x.OrderByDescending(rule => rule.CurrentRevision).First())
            .Where(rule => rule.IsEnabled)
            .Select(rule => new { Rule = rule, Revision = rule.Current, MediaMatch = rule.Current.MediaIds.Contains(mediaId, StringComparer.Ordinal), KeywordMatch = rule.Current.Keywords.Count == 0 || rule.Current.Keywords.Any(k => KeywordRegex(k).IsMatch(text)) })
            .Where(x => (x.Revision.MediaIds.Count == 0 || x.MediaMatch) && x.KeywordMatch)
            .OrderByDescending(x => x.MediaMatch)
            .ThenByDescending(x => x.Revision.Keywords.Count > 0)
            .ThenBy(x => x.Rule.CreatedAtUtc)
            .ThenBy(x => x.Rule.Id)
            .Select(x => x.Rule)
            .FirstOrDefault();
    }

    private static Regex KeywordRegex(string keyword) => new(
        $"(?<![\\p{{L}}\\p{{N}}_]){Regex.Escape(keyword)}(?![\\p{{L}}\\p{{N}}_])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
}
