using SmartEvent.Application.DTOs.Event;
using SmartEvent.Application.DTOs.EventBrowsing;

namespace SmartEvent.Application.Interfaces
{
    public interface IEventBrowsingService
    {
        Task<List<EventSummaryDto>> GetUpcomingEventsAsync();

        Task<List<EventSummaryDto>> GetActiveEventsAsync();
     

        Task<EventDetailDto> GetEventDetailsAsync(Guid eventId);

        Task<List<EventSummaryDto>> SearchEventsAsync(EventSearchRequestDto request);
    }
}
