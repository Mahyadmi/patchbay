using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages;

public sealed class NotificationsModel(CurrentUser me, NotificationService notify) : AppPage(me)
{
    public List<Notification> Items { get; private set; } = [];
    public void OnGet() => Items = notify.Latest(Me.Id);
    public IActionResult OnPost() => Do(() => notify.MarkRead(Me.Id), "All marked as read", "/notifications");
}
