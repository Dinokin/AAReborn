using System.Text.RegularExpressions;
using AAReborn.AssetLoading;

namespace AAReborn.Ui;

internal readonly record struct SubtitleSubstitutions(string? SubjectName = null, string? InitiatorItem = null, string? RecipientItem = null, string? MeetingRoomName = null);

internal static class SubtitleCaption
{
    internal static string? Find(string voiceMemberName, SubtitleSubstitutions substitutions = default)
    {
        if (Assets.Instance.Subtitles.Find(voiceMemberName) is not { } text)
            return null;

        // DEVIATION: original reused the last resolved subject; now uses the current line's subject. Reason: concurrent speakers have independent topics.
        // DEVIATION: original only substituted the subject marker; now also fills trade and meeting markers. Reason: show the selected items and room in campus requests.
        string caption = Regex.Replace(text, "[@$#*]", ResolveMarker);

        return string.IsNullOrWhiteSpace(caption) ? null : caption;

        string ResolveMarker(Match marker)
        {
            return marker.ValueSpan[0] switch
            {
                '@' => substitutions.SubjectName ?? "",
                '$' => substitutions.InitiatorItem ?? "$",
                '#' => substitutions.RecipientItem ?? "#",
                '*' => substitutions.MeetingRoomName ?? "*",
                _ => marker.Value
            };
        }
    }
}