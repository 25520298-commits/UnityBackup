using GameBackend.Data;
using GameBackend.Models;
using GameBackend.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GameBackend.Controllers;

[ApiController]
[Route("api/chat")]
public class ChatController : ControllerBase
{
    private readonly GameHubService _gameHub;
    private readonly GameDbContext _db;

    public ChatController(GameHubService gameHub, GameDbContext db)
    {
        _gameHub = gameHub;
        _db = db;
    }

    public record GetOrCreateChannelRequest(string ChannelType, string? ReferenceId);
    public record SendChatRequest(Guid ChannelId, int SenderUserId, string Content);

    [HttpPost("channels")]
    public async Task<IActionResult> GetOrCreateChannel([FromBody] GetOrCreateChannelRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ChannelType))
            return BadRequest(new { message = "ChannelType là bắt buộc." });

        var channelType = request.ChannelType.Trim();
        var refId = string.IsNullOrWhiteSpace(request.ReferenceId) ? null : request.ReferenceId.Trim();

        var existing = await _db.ChatChannels
            .FirstOrDefaultAsync(c => c.ChannelType == channelType && c.ReferenceId == refId, ct);

        if (existing != null)
            return Ok(existing);

        var channel = new ChatChannel
        {
            ChannelType = channelType,
            ReferenceId = refId,
            CreatedAt = DateTime.UtcNow
        };

        _db.ChatChannels.Add(channel);
        await _db.SaveChangesAsync(ct);
        return Ok(channel);
    }

    [HttpGet("channels/{channelId:guid}/messages")]
    public async Task<IActionResult> GetMessages(
        Guid channelId,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var messages = await _db.ChatMessages
            .AsNoTracking()
            .Where(m => m.ChannelId == channelId)
            .OrderByDescending(m => m.CreatedAt)
            .Take(Math.Clamp(limit, 1, 200))
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(ct);

        return Ok(messages);
    }

    [HttpPost("messages")]
    public async Task<IActionResult> SendMessage([FromBody] SendChatRequest request, CancellationToken ct)
    {
        try
        {
            var created = await _gameHub.SendChatMessageAsync(
                request.ChannelId,
                request.SenderUserId,
                request.Content,
                ct);

            return Ok(created);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}