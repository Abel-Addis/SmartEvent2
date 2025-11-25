using Microsoft.EntityFrameworkCore;
using SmartEvent.Application.DTOs.Event;
using SmartEvent.Application.Interfaces;
using SmartEvent.Application.Interfaces.SmartEvent.Application.Interfaces;
using SmartEvent.Domain.Entities;
using SmartEvent.Domain.Enums;
using SmartEvent.Infrastructure.Persistence;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace SmartEvent.Infrastructure.Services
{
    public class EventService : IEventService
    {
        private readonly SmartEventDbContext _context;
        private readonly IPricingService _pricingService;
        private readonly ICloudinaryService _cloudinaryService;


        public EventService(SmartEventDbContext context, IPricingService pricingService ,ICloudinaryService cloudinaryService
            )
        {
            _context = context;
            _pricingService = pricingService;
            _cloudinaryService = cloudinaryService;
        }

        public async Task<EventResponseDto> CreateEventAsync(EventCreateDto dto, Guid organizerId)
        {
            var categoryExists = await _context.EventCategories.AnyAsync(c => c.Id == dto.CategoryId);

            if (!categoryExists)
                throw new Exception("select valid category or select category and try again");

            var ev = new Event
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizerId,
                Title = dto.Title,
                Description = dto.Description,
                CategoryId = dto.CategoryId,
                Venue = dto.Venue,
                Location = dto.Location,
                StartDate = dto.StartDate,
                EndDate = dto.EndDate,
                TotalCapacity = dto.TotalCapacity,
                Status = EventStatus.Draft
            };

            // Cloudinary folder for this event
            string eventFolder = $"events/{ev.Id}";

            // Build EventMediaDto
            var media = new EventMediaDto();

            // Keep track of uploaded files to delete if anything fails
            var uploadedFiles = new List<string>();

            try
            {
                // 1 Upload Cover Image
                if (dto.CoverImage != null)
                {
                    media.CoverImage = await _cloudinaryService.UploadImageAsync(dto.CoverImage, $"{eventFolder}/cover");
                    if (media.CoverImage == null)
                        throw new Exception("Cover image upload failed.");
                    uploadedFiles.Add(media.CoverImage);
                }

                //  Upload Additional Images
                media.AdditionalImages = new List<string>();
                if (dto.AdditionalImages?.Any() == true)
                {
                    foreach (var file in dto.AdditionalImages)
                    {
                        var imgUrl = await _cloudinaryService.UploadImageAsync(file, $"{eventFolder}/images");
                        if (imgUrl == null)
                            throw new Exception("Additional image upload failed.");
                        media.AdditionalImages.Add(imgUrl);
                        uploadedFiles.Add(imgUrl);
                    }
                }

                //  Upload Videos
                media.Videos = new List<string>();
                if (dto.Videos?.Any() == true)
                {
                    foreach (var file in dto.Videos)
                    {
                        var videoUrl = await _cloudinaryService.UploadVideoAsync(file, $"{eventFolder}/videos");
                        if (videoUrl == null)
                            throw new Exception("Video upload failed.");
                        media.Videos.Add(videoUrl);
                        uploadedFiles.Add(videoUrl);
                    }
                }

                //  Save media JSON
                ev.CoverImageUrl = System.Text.Json.JsonSerializer.Serialize(media);

                //  Add event to DB
                await _context.Events.AddAsync(ev);
                await _context.SaveChangesAsync();

                return await GetEventByIdAsync(ev.Id);
            }
            catch (Exception ex)
            {
                //  Something failed → delete all uploaded files
                foreach (var fileUrl in uploadedFiles)
                {
                    await _cloudinaryService.DeleteFileAsync(fileUrl);
                }

                throw new Exception("Event creation failed: " + ex.Message);
            }
        }




        public async Task<EventResponseDto> UpdateEventAsync(EventUpdateDto dto)
        {
            var categoryExists = await _context.EventCategories.AnyAsync(c => c.Id == dto.CategoryId);
            if (!categoryExists)
                throw new Exception("select valid category or select category and try again");

            var ev = await _context.Events
                .Include(e => e.TicketTypes)
                .ThenInclude(t => t.PricingRules)
                .FirstOrDefaultAsync(e => e.Id == dto.EventId);

            if (ev == null)
                throw new Exception("Event not found");

            ev.Title = dto.Title;
            ev.Description = dto.Description;
            ev.CategoryId = dto.CategoryId;
            ev.Venue = dto.Venue;
            ev.Location = dto.Location;
            ev.StartDate = dto.StartDate;
            ev.EndDate = dto.EndDate;
            ev.TotalCapacity = dto.TotalCapacity;

            // ------------------------------
            // Handle media files with Cloudinary
            // ------------------------------

            // Deserialize existing media JSON
            EventMediaDto media;
            if (!string.IsNullOrEmpty(ev.CoverImageUrl))
            {
                media = System.Text.Json.JsonSerializer.Deserialize<EventMediaDto>(ev.CoverImageUrl)
                        ?? new EventMediaDto();
            }
            else
            {
                media = new EventMediaDto();
            }

            // Keep track of newly uploaded files for cleanup if needed
            var newlyUploadedFiles = new List<string>();

            // Cloudinary folder for this event
            string eventFolder = $"events/{ev.Id}";

            try
            {
                // 1️⃣ Update Cover Image if provided
                if (dto.CoverImage != null)
                {
                    // Delete old cover image
                    if (!string.IsNullOrEmpty(media.CoverImage))
                        await _cloudinaryService.DeleteFileAsync(media.CoverImage);

                    media.CoverImage = await _cloudinaryService.UploadImageAsync(dto.CoverImage, $"{eventFolder}/cover");
                    if (media.CoverImage == null)
                        throw new Exception("Cover image upload failed.");
                    newlyUploadedFiles.Add(media.CoverImage);
                }

                // 2️⃣ Update Additional Images if provided
                if (dto.AdditionalImages?.Any() == true)
                {
                    media.AdditionalImages ??= new List<string>();
                    foreach (var file in dto.AdditionalImages)
                    {
                        var imgUrl = await _cloudinaryService.UploadImageAsync(file, $"{eventFolder}/images");
                        if (imgUrl == null)
                            throw new Exception("Additional image upload failed.");
                        media.AdditionalImages.Add(imgUrl);
                        newlyUploadedFiles.Add(imgUrl);
                    }
                }

                // 3️⃣ Update Videos if provided
                if (dto.Videos?.Any() == true)
                {
                    media.Videos ??= new List<string>();
                    foreach (var file in dto.Videos)
                    {
                        var videoUrl = await _cloudinaryService.UploadVideoAsync(file, $"{eventFolder}/videos");
                        if (videoUrl == null)
                            throw new Exception("Video upload failed.");
                        media.Videos.Add(videoUrl);
                        newlyUploadedFiles.Add(videoUrl);
                    }
                }

                // Serialize media back to CoverImageUrl
                ev.CoverImageUrl = System.Text.Json.JsonSerializer.Serialize(media);

                await _context.SaveChangesAsync();
                return await GetEventByIdAsync(ev.Id);
            }
            catch (Exception ex)
            {
                // If something failed → delete all newly uploaded files
                foreach (var fileUrl in newlyUploadedFiles)
                {
                    await _cloudinaryService.DeleteFileAsync(fileUrl);
                }

                throw new Exception("Event update failed: " + ex.Message);
            }
        }

        public async Task<bool> PublishEventAsync(Guid eventId)
        {
            var ev = await _context.Events
                .Include(e => e.TicketTypes)
                    .ThenInclude(t => t.PricingRules)
                .FirstOrDefaultAsync(e => e.Id == eventId);

            if (ev == null)
                throw new Exception("Event not found");

            //  active ticket types
            var activeTicketTypes = ev.TicketTypes.Where(t => t.IsActive).ToList();

            if (!activeTicketTypes.Any())
                throw new Exception("Cannot publish event: At least one active ticket type is required.");

            

            ev.Status = EventStatus.Published;
            await _context.SaveChangesAsync();
            return true;
        }



        public async Task<EventResponseDto> GetEventByIdAsync(Guid eventId)
        {
            var ev = await _context.Events
                .Include(e => e.TicketTypes)
                .ThenInclude(t => t.PricingRules)
                .Include(e => e.Category)
                .FirstOrDefaultAsync(e => e.Id == eventId);

            if (ev == null)
                throw new Exception("Event not found");

            return await MapEventToDtoAsync(ev);
        }

        public async Task<List<EventResponseDto>> GetOrganizerEventsAsync(Guid organizerId)
        {
            var events = await _context.Events
                .Where(e => e.OrganizerId == organizerId)
                .Include(e => e.TicketTypes)
                .ThenInclude(t => t.PricingRules)
                .Include(e => e.Category)
                .ToListAsync();

            var result = new List<EventResponseDto>();
            foreach (var ev in events)
                result.Add(await MapEventToDtoAsync(ev));

            return result;
        }

        public List<TicketTypeResponseDto> GetDefaultTicketTypes() => new()
        {
            new TicketTypeResponseDto { Name = "Regular", Description = "Standard ticket", BasePrice = 0 },
            new TicketTypeResponseDto { Name = "VIP", Description = "Premium access", BasePrice = 0 },
            new TicketTypeResponseDto { Name = "VVIP", Description = "Exclusive access", BasePrice = 0 }
        };

        public List<PricingRuleResponseDto> GetDefaultPricingRules() => new()
        {
            new PricingRuleResponseDto { RuleType = PricingRuleType.EarlyBird, Description = "Discount for early buyers (20% off before event start)", DiscountPercent = 20 },
            new PricingRuleResponseDto { RuleType = PricingRuleType.LastMinute, Description = "Discount for last-minute buyers (15% off in final 2 days)", LastNDaysBeforeEvent = 2, DiscountPercent = 15 },
            new PricingRuleResponseDto { RuleType = PricingRuleType.DemandBased, Description = "Increase price after 80% sold (+10%)", ThresholdPercentage = 80, PriceIncreasePercent = 10 }
        };

        #region Mappers 
        private async Task<EventResponseDto> MapEventToDtoAsync(Event ev)
        {
            var ticketDtos = new List<TicketTypeResponseDto>();
            foreach (var t in ev.TicketTypes)
                ticketDtos.Add(await MapTicketTypeToDtoAsync(t));

            // Deserialize JSON to Media
            EventMediaDto? media = null;
            if (!string.IsNullOrEmpty(ev.CoverImageUrl))
            {
                try
                {
                    media = System.Text.Json.JsonSerializer.Deserialize<EventMediaDto>(ev.CoverImageUrl);
                }
                catch
                {
                    media = null;
                }
            }

            return new EventResponseDto
            {
                EventId = ev.Id,
                Title = ev.Title,
                Description = ev.Description,
                CategoryName = ev.Category?.Name ?? "",
                Venue = ev.Venue,
                Location = ev.Location,
                StartDate = ev.StartDate,
                EndDate = ev.EndDate,
                TotalCapacity = ev.TotalCapacity,
                Status = ev.Status.ToString(),
                Media = media,  // only Media now
                TicketTypes = ticketDtos
            };
        }

        private async Task<TicketTypeResponseDto> MapTicketTypeToDtoAsync(TicketType t)
        {
            decimal currentPrice = await _pricingService.GetCurrentPriceAsync(t.Id);
            return new TicketTypeResponseDto
            {
                Id = t.Id,
                Name = t.Name,
                Description = t.Description,
                BasePrice = t.BasePrice,
                Quantity = t.Quantity,
                Sold = t.Sold,
                CurrentPrice = currentPrice,
                PricingRules = t.PricingRules.Select(r => new PricingRuleResponseDto
                {
                    Id = r.Id,
                    RuleType = r.RuleType,
                    Description = r.Description,
                    StartDate = r.StartDate,
                    EndDate = r.EndDate,
                    DiscountPercent = r.DiscountPercent,
                    LastNDaysBeforeEvent = r.LastNDaysBeforeEvent,
                    ThresholdPercentage = r.ThresholdPercentage,
                    PriceIncreasePercent = r.PriceIncreasePercent,
                    IsActive = r.IsActive
                }).ToList()
            };
        }
        #endregion
    }
}
