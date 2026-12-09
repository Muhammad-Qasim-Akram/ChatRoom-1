using System.Security.Claims;
using ChatRoom.Api.Dtos;
using ChatRoom.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ChatRoom.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/chat/rooms")]
public class RoomsController : ControllerBase
{
    private readonly IRoomsService _rooms;
    private readonly IMessagesService _messages;
    public RoomsController(IRoomsService rooms, IMessagesService messages)
    {
        _rooms = rooms;
        _messages = messages;
    }

    static long UserId(ClaimsPrincipal u) => long.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<ActionResult<List<RoomDto>>> List(CancellationToken ct)
        => Ok(await _rooms.ListAsync(UserId(User), ct));

    [HttpPost]
    public async Task<ActionResult<RoomDto>> Create([FromBody] CreateRoomRequest req, CancellationToken ct)
    {
        var room = await _rooms.CreateAsync(UserId(User), req, ct);
        return StatusCode(StatusCodes.Status201Created, room);
    }

    [HttpPost("{slug}/members")]
    public async Task<ActionResult<RoomDto>> AddMembers(string slug, [FromBody] AddMembersRequest req, CancellationToken ct)
        => Ok(await _rooms.AddMembersAsync(UserId(User), slug, req.Members ?? new(), ct));

    [HttpDelete("{slug}/members/{username}")]
    public async Task<IActionResult> RemoveMember(string slug, string username, CancellationToken ct)
    {
        var result = await _rooms.RemoveMemberAsync(UserId(User), slug, username, ct);
        if (result is null) return NotFound(new { detail = "Not found." });
        return NoContent();
    }

    [HttpPost("{slug}/leave")]
    public async Task<IActionResult> Leave(string slug, CancellationToken ct)
    {
        var result = await _rooms.LeaveAsync(UserId(User), slug, ct);
        if (!result) return NotFound(new { detail = "Not found." });
        return NoContent();
    }

    [HttpDelete("{slug}")]
    public async Task<IActionResult> Delete(string slug, CancellationToken ct)
    {
        var result = await _rooms.DeleteAsync(UserId(User), slug, ct);
        if (!result) return NotFound(new { detail = "Not found." });
        return NoContent();
    }

    [HttpGet("{slug}")]
    public async Task<ActionResult<RoomDetailDto>> Detail(string slug, CancellationToken ct)
    {
        var room = await _rooms.GetBySlugAsync(UserId(User), slug, ct);
        return room is null ? NotFound(new { detail = "Not found." }) : Ok(room);
    }

    [HttpPost("{slug}/join")]
    public async Task<IActionResult> Join(string slug, CancellationToken ct)
    {
        var message = await _rooms.JoinAsync(UserId(User), slug, ct);
        return message is null
            ? NotFound(new { error = "room not found" })
            : Ok(new { message });
    }

    [HttpGet("{slug}/messages")]
    public async Task<ActionResult<List<MessageDto>>> Messages(string slug, [FromQuery] long? before, CancellationToken ct)
        => Ok(await _messages.ListAsync(UserId(User), slug, before, ct));

    [HttpGet("search-users")]
    public async Task<ActionResult<List<UserSearchResultDto>>> SearchUsers([FromQuery] string q, CancellationToken ct)
        => Ok(await _rooms.SearchUsersAsync(UserId(User), q, ct));
}