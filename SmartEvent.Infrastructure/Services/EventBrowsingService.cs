using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartEvent.Application.DTOs.Event;
using SmartEvent.Application.DTOs.EventBrowsing;
using SmartEvent.Application.Interfaces;
using SmartEvent.Domain.Entities;
using SmartEvent.Domain.Enums;
using SmartEvent.Infrastructure.Persistence;

namespace SmartEvent.Infrastructure.Services
{
    public class EventBrowsingService : IEventBrowsingService
    {
        private readonly SmartEventDbContext _context;
        private readonly IPricingService _pricingService;

        public EventBrowsingService(SmartEventDbContext context, IPricingService pricingService)
        {
            _context = context;
            _pricingService = pricingService;
        }


        public async Task<List<EventSummaryDto>> GetActiveEventsAsync()
        {
            var events = await _context.Events
                .Where(e => e.Status == EventStatus.Published)
                .Include(e => e.TicketTypes)
                .Include(e => e.Category)
                .ToListAsync();

            return events.Select(e =>
            {
                EventMediaDto? media = null;

                if (!string.IsNullOrWhiteSpace(e.CoverImageUrl))
                {
                    try
                    {
                        media = System.Text.Json.JsonSerializer.Deserialize<EventMediaDto>(e.CoverImageUrl);
                    }
                    catch { }
                }

                return new EventSummaryDto
                {
                    EventId = e.Id,
                    Title = e.Title,

                    
                    BannerImageUrl = media?.CoverImage,

                    Venue = e.Venue,
                    StartDate = e.StartDate,
                    EndDate = e.EndDate,
                    CategoryName = e.Category?.Name ?? "",
                    LowestTicketPrice = GetLowestTicketPrice(e.TicketTypes),
                    IsSoldOut = e.TicketTypes.All(t => t.Quantity <= 0)
                };
            }).ToList();
        }



        public async Task<List<EventSummaryDto>> GetUpcomingEventsAsync()
        {
            var now = DateTime.UtcNow;

            var events = await _context.Events
                .Where(e => e.StartDate >= now && e.Status == EventStatus.Published)
                .Include(e => e.TicketTypes)
                .Include(e => e.Category)
                .ToListAsync();

            return events.Select(e =>
            {
                EventMediaDto? media = null;

                if (!string.IsNullOrWhiteSpace(e.CoverImageUrl))
                {
                    try
                    {
                        media = System.Text.Json.JsonSerializer.Deserialize<EventMediaDto>(e.CoverImageUrl);
                    }
                    catch { }
                }

                return new EventSummaryDto
                {
                    EventId = e.Id,
                    Title = e.Title,

                   
                    BannerImageUrl = media?.CoverImage,

                    Venue = e.Venue,
                    StartDate = e.StartDate,
                    EndDate = e.EndDate,
                    CategoryName = e.Category?.Name ?? "",
                    LowestTicketPrice = GetLowestTicketPrice(e.TicketTypes),
                    IsSoldOut = e.TicketTypes.All(t => t.Quantity <= 0)
                };
            }).ToList();
        }


        public async Task<EventDetailDto> GetEventDetailsAsync(Guid eventId)
        {
          
            var evt = await _context.Events
                .Where(e => e.Id == eventId )
                .Select(e => new
                {
                    Event = e,
                    OrganizerName = _context.OrganizerProfiles
                        .Where(o => o.Id == e.OrganizerId)
                        .Select(o => o.BusinessName)
                        .FirstOrDefault()
                })
                .FirstOrDefaultAsync();

            if (evt == null)
                throw new KeyNotFoundException("Event not found.");

      
            EventMediaDto? media = null;
            if (!string.IsNullOrEmpty(evt.Event.CoverImageUrl))
            {
                try
                {
                    media = System.Text.Json.JsonSerializer.Deserialize<EventMediaDto>(evt.Event.CoverImageUrl);
                }
                catch
                {
                    media = null; // fallback if JSON is invalid
                }
            }

           
            var tickets = await _context.TicketTypes
                .Where(tt => tt.EventId == evt.Event.Id)
                .ToListAsync();

           
            var ticketDtos = new List<TicketTypeDto>();
            foreach (var t in tickets)
            {
                var finalPrice = await _pricingService.GetCurrentPriceAsync(t.Id);

                ticketDtos.Add(new TicketTypeDto
                {
                    TicketTypeId = t.Id,
                    Name = t.Name,
                    Description = t.Description,
                    BasePrice = t.BasePrice,
                    FinalPrice = finalPrice,
                    IsAvailable = t.Quantity > 0 && evt.Event.StartDate > DateTime.UtcNow,
                    IsSoldOut = t.Quantity <= 0
                });
            }

        
            return new EventDetailDto
            {
                EventId = evt.Event.Id,
                Title = evt.Event.Title,
                Description = evt.Event.Description,
                Venue = evt.Event.Venue,
                Location = evt.Event.Location,
                OrganizerName = evt.OrganizerName ?? "Unknown",
                StartDate = evt.Event.StartDate,
                EndDate = evt.Event.EndDate,
                LowestTicketPrice = GetLowestTicketPrice(tickets),
                TicketTypes = ticketDtos,
                Media = media
            };
        }

        public async Task<List<EventSummaryDto>> SearchEventsAsync(EventSearchRequestDto request)
        {
            var query = _context.Events
                .Where(e => e.Status == EventStatus.Published)
                .Include(e => e.TicketTypes)
                .Include(e => e.Category)
                .AsQueryable();

            // keyword search
            if (!string.IsNullOrWhiteSpace(request.Keyword))
            {
                query = query.Where(e =>
                    e.Title.Contains(request.Keyword) ||
                    e.Description.Contains(request.Keyword) ||
                    e.Venue.Contains(request.Keyword));
            }

            if (!string.IsNullOrWhiteSpace(request.OrganizerName))
            {
                query = query.Where(e =>
                    _context.OrganizerProfiles
                        .Any(o => o.Id == e.OrganizerId &&
                                  o.BusinessName.Contains(request.OrganizerName)));
            }

            if (!string.IsNullOrWhiteSpace(request.CategoryName))
            {
                query = query.Where(e => e.Category.Name.Contains(request.CategoryName));
            }

            if (!string.IsNullOrWhiteSpace(request.Venue))
            {
                query = query.Where(e => e.Venue.Contains(request.Venue));
            }

            if (request.StartDateFrom != null)
                query = query.Where(e => e.StartDate >= request.StartDateFrom);

            if (request.StartDateTo != null)
                query = query.Where(e => e.StartDate <= request.StartDateTo);


            // PRICE RANGE
            if (request.MinPrice != null)
                query = query.Where(e => e.TicketTypes.Any(t => t.BasePrice >= request.MinPrice));

            if (request.MaxPrice != null)
                query = query.Where(e => e.TicketTypes.Any(t => t.BasePrice <= request.MaxPrice));


            var events = await query.ToListAsync();

            return events.Select(e =>
            {
                EventMediaDto? media = null;

                if (!string.IsNullOrWhiteSpace(e.CoverImageUrl))
                {
                    try
                    {
                        media = JsonSerializer.Deserialize<EventMediaDto>(e.CoverImageUrl);
                    }
                    catch { }
                }

                return new EventSummaryDto
                {
                    EventId = e.Id,
                    Title = e.Title,
                    BannerImageUrl = media?.CoverImage,
                    Venue = e.Venue,
                    StartDate = e.StartDate,
                    EndDate = e.EndDate,
                    CategoryName = e.Category?.Name ?? "",
                    LowestTicketPrice = GetLowestTicketPrice(e.TicketTypes),
                    IsSoldOut = e.TicketTypes.All(t => t.Quantity <= 0)
                };

            }).ToList();
        }


        // Utility
        private decimal GetLowestTicketPrice(IEnumerable<TicketType> ticketTypes)
        {
            var availableTypes = ticketTypes
                .Where(t => t.Quantity > 0)
                .Select(t => t.BasePrice);

            return availableTypes.Any() ? availableTypes.Min() : 0;
        }
    }
}
