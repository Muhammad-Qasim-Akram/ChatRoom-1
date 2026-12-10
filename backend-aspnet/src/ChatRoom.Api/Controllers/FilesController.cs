using System.Security.Claims;
using ChatRoom.Api.Dtos;
using ChatRoom.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ChatRoom.Api.Controllers;

// File upload/download endpoints. All authorization uses the shared room-access check
// inside FilesService; this controller only reads the caller's id.
[ApiController]
[Authorize]
[Route("api/files")]
public class FilesController : ControllerBase
{
    private readonly IFileService _files;
    public FilesController(IFileService files) => _files = files;

    static long UserId(ClaimsPrincipal u) => long.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpPost("init")]
    public async Task<ActionResult<InitFileResponse>> Init([FromBody] InitFileRequest req, CancellationToken ct)
        => Ok(await _files.InitAsync(UserId(User), req, ct));

    [HttpGet("{id:long}/parts")]
    public async Task<ActionResult<PartsResponse>> Parts(long id, CancellationToken ct)
        => Ok(await _files.GetPartsAsync(UserId(User), id, ct));

    [HttpPost("{id:long}/resume")]
    public async Task<ActionResult<ResumeFileResponse>> Resume(long id, CancellationToken ct)
        => Ok(await _files.ResumeAsync(UserId(User), id, ct));

    [HttpPost("{id:long}/complete")]
    public async Task<ActionResult<CompleteFileResponse>> Complete(long id, [FromBody] CompleteFileRequest req, CancellationToken ct)
        => Ok(await _files.CompleteAsync(UserId(User), id, req, ct));

    [HttpPost("{id:long}/abort")]
    public async Task<IActionResult> Abort(long id, CancellationToken ct)
    {
        await _files.AbortAsync(UserId(User), id, ct);
        return Ok(new { message = "aborted" });
    }

    // Phase 2: prove possession of the claimed ranges to unlock a dedup hit.
    [HttpPost("{id:long}/possession")]
    public async Task<IActionResult> Possession(long id, [FromBody] PossessionRequest req, CancellationToken ct)
    {
        await _files.PossessionAsync(UserId(User), id, req, ct);
        return Ok(new { message = "verified" });
    }

    [HttpGet("{id:long}/download")]
    public async Task<ActionResult<DownloadResponse>> Download(long id, CancellationToken ct)
        => Ok(await _files.DownloadAsync(UserId(User), id, ct));

    [HttpGet("{id:long}/thumbnail")]
    public async Task<ActionResult<DownloadResponse>> Thumbnail(long id, CancellationToken ct)
        => Ok(await _files.ThumbnailAsync(UserId(User), id, ct));

    // Avatar download - any authenticated user can access if file is an avatar
    [HttpGet("avatars/{fileId:long}")]
    public async Task<ActionResult<DownloadResponse>> DownloadAvatar(long fileId, CancellationToken ct)
        => Ok(await _files.DownloadAvatarAsync(UserId(User), fileId, ct));
}