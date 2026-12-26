namespace Patchbay.Domain;

/// <summary>The words people see. Keeping them together keeps the wording consistent.</summary>
public static class Labels
{
    public static string Of(Enum value) => value switch
    {
        TicketStatus.InProgress => "In progress",
        TicketStatus.Waiting => "Waiting for reply",
        AssetStatus.InUse => "In use",
        AssetStatus.InStock => "In stock",
        AssetStatus.InRepair => "In repair",
        Audience.ItTeam => "IT team only",
        Role.Agent => "IT agent",
        SlaState.OnTrack => "On track",
        SlaState.DueSoon => "Due soon",
        SlaState.Done => "On time",
        _ => value.ToString()
    };

    public static string Impact(Level level) => level switch { Level.Low => "One person", Level.Medium => "A team", _ => "The whole company" };
    public static string Urgency(Level level) => level switch { Level.Low => "Can still work", Level.Medium => "Work is slower", _ => "Can't work" };

    public static string Duration(double minutes) => minutes switch
    {
        < 1 => "under 1 min",
        < 60 => $"{Math.Round(minutes)} min",
        >= 600 and < 1440 => $"{Math.Floor(minutes / 60)} h",
        < 1440 => $"{Math.Floor(minutes / 60)} h" + (Math.Floor(minutes % 60) is > 0 and var m ? $" {m} min" : ""),
        _ => $"{Math.Floor(minutes / 1440)} d" + (Math.Floor(minutes % 1440 / 60) is > 0 and var h ? $" {h} h" : "")
    };

    public static string Ago(DateTime utc, DateTime now)
    {
        var gap = now - utc;
        if (gap.TotalMinutes < 1) return "just now";
        if (gap.TotalMinutes < 60) return $"{(int)gap.TotalMinutes} min ago";
        if (gap.TotalHours < 24) return $"{(int)gap.TotalHours} h ago";
        if (gap.TotalDays < 7) return $"{(int)gap.TotalDays} d ago";
        return utc.ToLocalTime().ToString(utc.Year == now.Year ? "d MMM" : "d MMM yyyy");
    }

    public static string Size(long bytes) => bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024)} KB" : $"{bytes / 1048576.0:0.0} MB";
}
