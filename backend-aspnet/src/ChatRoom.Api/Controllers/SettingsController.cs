using System.Security.Claims;
using ChatRoom.Api.Dtos;
using ChatRoom.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ChatRoom.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/chat/settings")]
public class SettingsController : ControllerBase
{
    private readonly ISettingsService _settings;
    public SettingsController(ISettingsService settings) => _settings = settings;

    static long UserId(ClaimsPrincipal u) => long.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<ActionResult<UserSettingsDto>> Get(CancellationToken ct)
    {
        var dto = await _settings.GetAsync(UserId(User), ct);
        return Ok(dto);
    }

    [HttpPut]
    public async Task<ActionResult<UserSettingsDto>> Update([FromBody] UpdateSettingsRequest req, CancellationToken ct)
    {
        var dto = await _settings.UpdateAsync(UserId(User), req, ct);
        return Ok(dto);
    }
}