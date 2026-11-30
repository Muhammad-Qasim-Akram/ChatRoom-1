using System.Security.Claims;
using ChatRoom.Api.Dtos;
using ChatRoom.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ChatRoom.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/chat/notifications")]
public class NotificationsController : ControllerBase
{
    private readonly INotificationsService _notifications;
    public NotificationsController(INotificationsService notifications) => _notifications = notifications;

    static long UserId(ClaimsPrincipal u) => long.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<ActionResult<List<NotificationDto>>> List(CancellationToken ct)
        => Ok(await _notifications.ListUnreadAsync(UserId(User), ct));

    [HttpPost("read")]
    public async Task<IActionResult> MarkRead(CancellationToken ct)
    {
        await _notifications.MarkAllReadAsync(UserId(User), ct);
        return Ok(new { message = "all marked as read" });
    }

    [HttpGet("unread-count")]
    public async Task<ActionResult<object>> UnreadCount(CancellationToken ct)
        => Ok(new { count = await _notifications.UnreadCountAsync(UserId(User), ct) });
}