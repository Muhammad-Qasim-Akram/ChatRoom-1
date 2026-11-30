using System.Security.Claims;
using ChatRoom.Api.Dtos;
using ChatRoom.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ChatRoom.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/chat/messages/{messageId:long}/react")]
public class ReactionsController : ControllerBase
{
    private readonly IReactionsService _reactions;
    public ReactionsController(IReactionsService reactions) => _reactions = reactions;

    [HttpPost]
    public async Task<IActionResult> React(long messageId, [FromBody] ReactRequest req, CancellationToken ct)
    {
        var userId = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var (status, body) = await _reactions.ToggleAsync(messageId, userId, req.Emoji, ct);
        return StatusCode(status, body); // 201 (added) or 200 (removed)
    }
}