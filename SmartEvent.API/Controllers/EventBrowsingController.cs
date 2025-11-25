using Microsoft.AspNetCore.Mvc;
using SmartEvent.Application.DTOs.EventBrowsing;
using SmartEvent.Application.Interfaces;

namespace SmartEvent.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class EventBrowsingController : ControllerBase
    {
        private readonly IEventBrowsingService _eventBrowsingService;

        public EventBrowsingController(IEventBrowsingService eventBrowsingService)
        {
            _eventBrowsingService = eventBrowsingService;
        }

        // Get all active events (not ended yet)
        [HttpGet("activeEvents")]
        public async Task<ActionResult<List<EventSummaryDto>>> GetActiveEvents()
        {
            var events = await _eventBrowsingService.GetActiveEventsAsync();
            return Ok(events);
        }

        [HttpGet("detailEvent{eventId}")]
        public async Task<ActionResult<EventDetailDto>> GetEventDetails(Guid eventId)
        {
            try
            {
                var eventDetail = await _eventBrowsingService.GetEventDetailsAsync(eventId);
                return Ok(eventDetail);
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { Message = "Event not found." });
            }
        }

            [HttpGet("upcomingEvents")]
        public async Task<ActionResult<List<EventSummaryDto>>> GetUpcomingEvents()
        {
            var events = await _eventBrowsingService.GetUpcomingEventsAsync();
            return Ok(events);
        }

        [HttpPost("Eventsearch")]
        public async Task<IActionResult> SearchEvents([FromForm] EventSearchRequestDto req)
        {
            var result = await _eventBrowsingService.SearchEventsAsync(req);
            return Ok(result);
        }



    }
}
