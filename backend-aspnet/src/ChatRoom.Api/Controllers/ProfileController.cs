using System.Security.Claims;
using ChatRoom.Api.Dtos;
using ChatRoom.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ChatRoom.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/chat/profile")]
public class ProfileController : ControllerBase
{
    private readonly IProfileService _profile;
    public ProfileController(IProfileService profile) => _profile = profile;

    static long UserId(ClaimsPrincipal u) => long.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("{username}")]
    public async Task<ActionResult<UserProfileDto>> Get(string username, CancellationToken ct)
    {
        var dto = await _profile.GetAsync(username, ct);
        return dto is null ? NotFound(new { detail = "Not found." }) : Ok(dto);
    }

    [HttpPut("{username}")]
    public async Task<ActionResult<UserProfileDto>> UpdatePut(string username, [FromBody] UpdateProfileRequest req, CancellationToken ct)
        => await Update(username, req, ct);

    [HttpPatch("{username}")]
    public async Task<ActionResult<UserProfileDto>> UpdatePatch(string username, [FromBody] UpdateProfileRequest req, CancellationToken ct)
        => await Update(username, req, ct);

    private async Task<ActionResult<UserProfileDto>> Update(string username, UpdateProfileRequest req, CancellationToken ct)
    {
        var dto = await _profile.UpdateAsync(username, UserId(User), req, ct);
        return dto is null ? NotFound(new { detail = "Not found." }) : Ok(dto);
    }
}