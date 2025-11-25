using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartEvent.Application.DTOs.Feedback;
using SmartEvent.Application.Interfaces;
using System;
using System.Security.Claims;
using System.Threading.Tasks;

namespace SmartEvent.API.Controllers
{
    [ApiController]
    [Route("api/feedback")]
    public class EventFeedbackController : ControllerBase
    {
        private readonly IEventFeedbackService _feedbackService;

        public EventFeedbackController(IEventFeedbackService feedbackService)
        {
            _feedbackService = feedbackService;
        }

        private Guid GetUserId()
        {
            var id = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
            return Guid.Parse(id!);
        }

        // 1) Get eligible events
        [Authorize]
        [HttpGet("eligible")]
        public async Task<IActionResult> GetEligibleEvents()
        {
            var userId = GetUserId();
            var events = await _feedbackService.GetEligibleEventsForFeedbackAsync(userId);
            return Ok(events);
        }

        // 2) Submit feedback
        [Authorize]
        [HttpPost("{eventId}")]
        public async Task<IActionResult> Submit(Guid eventId, [FromBody] CreateFeedbackDto dto)
        {
            var userId = GetUserId();
            var result = await _feedbackService.SubmitFeedbackAsync(eventId, dto, userId);
            return Ok(result);
        }

        // 3) Update feedback
        [Authorize]
        [HttpPut("{feedbackId}")]
        public async Task<IActionResult> Update(Guid feedbackId, [FromBody] UpdateFeedbackDto dto)
        {
            var userId = GetUserId();
            var result = await _feedbackService.UpdateFeedbackAsync(feedbackId, dto, userId);
            return Ok(result);
        }

        // 4) Delete feedback
        [Authorize]
        [HttpDelete("{feedbackId}")]
        public async Task<IActionResult> Delete(Guid feedbackId)
        {
            var userId = GetUserId();
            var ok = await _feedbackService.DeleteFeedbackAsync(feedbackId, userId);
            if (!ok) return NotFound();
            return Ok(new { message = "Feedback deleted" });
        }

        // 5) Public - get feedbacks for an event
        [HttpGet("event/{eventId}")]
        public async Task<IActionResult> GetEventFeedbacks(Guid eventId)
        {
            var list = await _feedbackService.GetFeedbacksForEventAsync(eventId);
            return Ok(list);
        }

        // 6) Public - summary
        [HttpGet("event/{eventId}/summary")]
        public async Task<IActionResult> GetSummary(Guid eventId)
        {
            var summary = await _feedbackService.GetEventFeedbackSummaryAsync(eventId);
            return Ok(summary);
        }

        // 7) Get my feedback for event (Option C)
        [Authorize]
        [HttpGet("me/{eventId}")]
        public async Task<IActionResult> MyFeedbackForEvent(Guid eventId)
        {
            var userId = GetUserId();
            var result = await _feedbackService.GetUserFeedbackForEventAsync(userId, eventId);
            return Ok(result);
        }

        // 8) My history
        [Authorize]
        [HttpGet("me/history")]
        public async Task<IActionResult> MyHistory()
        {
            var userId = GetUserId();
            var list = await _feedback_service_GetUserHistory(userId);
            return Ok(list);
        }

        // small wrapper to decouple if you want to extend auth handling later
        private Task<List<FeedbackViewDto>> _feedback_service_GetUserHistory(Guid userId) =>
            _feedbackService.GetUserFeedbackHistoryAsync(userId);
    }
}
