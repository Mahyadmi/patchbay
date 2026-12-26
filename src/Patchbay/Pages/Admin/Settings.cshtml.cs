using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages.Admin;

public sealed class SettingsModel(CurrentUser me, SettingsService settings) : AppPage(me)
{
    private const string Here = "/admin/settings";
    public SettingsService Settings { get; } = settings;

    public IActionResult OnPostGeneral(string? company, TimeOnly start, TimeOnly end, int[] days) => Do(() => Settings.SaveGeneral(company ?? "", start, end, days, Me.Id), "Settings saved", Here);
    public IActionResult OnPostTarget(Priority priority, double response, double resolve) => Do(() => Settings.SaveTarget(priority, (int)Math.Round(response * 60), (int)Math.Round(resolve * 60), Me.Id), "Targets saved. They apply to new tickets.", Here + "#targets");
    public IActionResult OnPostCategory(long? id, string? name, string? hint, bool active) => Do(() => Settings.SaveCategory(id, name ?? "", hint ?? "", active, Me.Id), "Category saved", Here + "#categories");
    public IActionResult OnPostCanned(long? id, string? title, string? body) => Do(() => Settings.SaveCannedReply(id, title ?? "", body ?? ""), "Reply saved", Here + "#replies");
    public IActionResult OnPostDeleteCanned(long id) => Do(() => Settings.DeleteCannedReply(id), "Reply deleted", Here + "#replies");
}
