using Microsoft.EntityFrameworkCore;
using SmartEvent.Application.DTOs.EventFeedback;
using SmartEvent.Application.DTOs.Feedback;
using SmartEvent.Application.Interfaces;
using SmartEvent.Domain.Entities;
using SmartEvent.Domain.Enums;
using SmartEvent.Infrastructure.Persistence;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SmartEvent.Infrastructure.Services
{
    public class EventFeedbackService : IEventFeedbackService
    {
        private readonly SmartEventDbContext _context;
        private readonly INotificationService _notificationService;

        public EventFeedbackService(SmartEventDbContext context, INotificationService notificationService)
        {
            _context = context;
            _notificationService = notificationService;
        }

        // --------------------------
        // Eligible events (single optimized query)
        // --------------------------
        public async Task<List<EligibleEventForFeedbackDto>> GetEligibleEventsForFeedbackAsync(Guid userId)
        {
            // Single query: confirmed bookings whose event ended and user has not given feedback
            var query = _context.Bookings
                .AsNoTracking()
                .Where(b => b.UserId == userId && b.Status == BookingStatus.Confirmed && b.Event.EndDate < DateTime.UtcNow)
                .Select(b => b.Event)
                .Distinct();

            // Exclude events already having feedback by this user
            var eligible = await query
                .Where(e => !_context.EventFeedbacks.Any(f => f.EventId == e.Id && f.UserId == userId))
                .Select(e => new EligibleEventForFeedbackDto
                {
                    EventId = e.Id,
                    Title = e.Title,
                    EndDate = e.EndDate,
                    OrganizerName = _context.Users.Where(u => u.Id == e.OrganizerId).Select(u => u.FullName).FirstOrDefault() ?? "Organizer",
                    CoverImageUrl = e.CoverImageUrl
                })
                .ToListAsync();

            return eligible;
        }

        // --------------------------
        // Submit feedback
        // --------------------------
        public async Task<FeedbackViewDto> SubmitFeedbackAsync(Guid eventId, CreateFeedbackDto dto, Guid userId)
        {
            var ev = await _context.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId);
            if (ev == null) throw new KeyNotFoundException("Event not found.");
            if (ev.EndDate >= DateTime.UtcNow) throw new InvalidOperationException("Event has not ended.");

            var hasBooking = await _context.Bookings.AnyAsync(b => b.EventId == eventId && b.UserId == userId && b.Status == BookingStatus.Confirmed);
            if (!hasBooking) throw new InvalidOperationException("You can only give feedback for events you attended.");

            var alreadySubmitted = await _context.EventFeedbacks.AnyAsync(f => f.EventId == eventId && f.UserId == userId);
            if (alreadySubmitted) throw new InvalidOperationException("You already submitted feedback for this event.");

            var feedback = new EventFeedback
            {
                Id = Guid.NewGuid(),
                EventId = eventId,
                UserId = userId,
                Rating = dto.Rating,
                Comment = dto.Comment,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            _context.EventFeedbacks.Add(feedback);
            await _context.SaveChangesAsync();

            // Notify user
            await _notificationService.SendNotificationAsync(userId, "Feedback received",
                $"Thanks — your feedback for '{ev.Title}' has been saved.", NotificationType.General);

            // Notify organizer (best-effort)
            try
            {
                await _notification_service_safe(ev.OrganizerId,
                    "New feedback",
                    $"Your event '{ev.Title}' received a new feedback.");
            }
            catch { /* swallow to avoid breaking user flow */ }

            var user = await _context.Users.FindAsync(userId);

            return new FeedbackViewDto
            {
                FeedbackId = feedback.Id,
                Rating = feedback.Rating,
                Comment = feedback.Comment,
                UserName = user?.FullName ?? "Anonymous",
                UserAvatarUrl = null,
                CreatedAt = feedback.CreatedAt
            };
        }

        // helper wrapper to call notification safely
        private async Task _notification_service_safe(Guid targetUserId, string title, string message)
        {
            try
            {
                await _notificationService.SendNotificationAsync(targetUserId, title, message, NotificationType.General);
            }
            catch
            {
                // ignore
            }
        }

        // --------------------------
        // Update feedback (owner only)
        // --------------------------
        public async Task<FeedbackViewDto> UpdateFeedbackAsync(Guid feedbackId, UpdateFeedbackDto dto, Guid userId)
        {
            var feedback = await _context.EventFeedbacks.FirstOrDefaultAsync(f => f.Id == feedbackId && f.UserId == userId);
            if (feedback == null) throw new KeyNotFoundException("Feedback not found or access denied.");

            feedback.Rating = dto.Rating;
            feedback.Comment = dto.Comment;
            feedback.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();

            var user = await _context.Users.FindAsync(userId);

            return new FeedbackViewDto
            {
                FeedbackId = feedback.Id,
                Rating = feedback.Rating,
                Comment = feedback.Comment,
                UserName = user?.FullName ?? "Anonymous",
                UserAvatarUrl = null,
                CreatedAt = feedback.CreatedAt
            };
        }

        // --------------------------
        // Delete feedback (owner only)
        // --------------------------
        public async Task<bool> DeleteFeedbackAsync(Guid feedbackId, Guid userId)
        {
            var feedback = await _context.EventFeedbacks.FirstOrDefaultAsync(f => f.Id == feedbackId && f.UserId == userId);
            if (feedback == null) return false;

            _context.EventFeedbacks.Remove(feedback);
            await _context.SaveChangesAsync();
            return true;
        }

        // --------------------------
        // Get user's feedback history
        // --------------------------
        public async Task<List<FeedbackViewDto>> GetUserFeedbackHistoryAsync(Guid userId)
        {
            var list = await _context.EventFeedbacks
                .Where(f => f.UserId == userId)
                .Include(f => f.Event)
                .Include(f=>f.User)
                .OrderByDescending(f => f.CreatedAt)
                .ToListAsync();
            var user = await _context.EventFeedbacks.FindAsync(userId);
            return list.Select(f => new FeedbackViewDto
            {
                FeedbackId = f.Id,
                Rating = f.Rating,
                Comment = f.Comment,
                UserName =f.User?.FullName ??"unknown" ,
               // UserAvatarUrl =f.User ?.userAvatarUrl ??"none",
                CreatedAt = f.CreatedAt
            }).ToList();
        }

        // --------------------------
        // Public: get all feedbacks for event
        // --------------------------
        public async Task<List<FeedbackViewDto>> GetFeedbacksForEventAsync(Guid eventId)
        {
            var list = await _context.EventFeedbacks
                .Where(f => f.EventId == eventId)
                .Include(f => f.User)
                .OrderByDescending(f => f.CreatedAt)
                .ToListAsync();

            return list.Select(f => new FeedbackViewDto
            {
                FeedbackId = f.Id,
                Rating = f.Rating,
                Comment = f.Comment,
                UserName = f.User?.FullName ?? "Anonymous",
                UserAvatarUrl = null,
                CreatedAt = f.CreatedAt
            }).ToList();
        }

        // --------------------------
        // Public: summary
        // --------------------------
        public async Task<EventFeedbackSummaryDto> GetEventFeedbackSummaryAsync(Guid eventId)
        {
            var query = _context.EventFeedbacks.Where(f => f.EventId == eventId);

            var avgRating = await query.AverageAsync(f => (double?)f.Rating) ?? 0;
            var total = await query.CountAsync();
            var feedbacks = await GetFeedbacksForEventAsync(eventId);

            return new EventFeedbackSummaryDto
            {
                EventId = eventId,
                AverageRating = avgRating,
                TotalFeedbacks = total,
                Feedbacks = feedbacks
            };
        }

        // --------------------------
        // User feedback for event (Option C)
        // --------------------------
        public async Task<UserFeedbackForEventDto?> GetUserFeedbackForEventAsync(Guid userId, Guid eventId)
        {
            // Load event basic info (no tracking)
            var ev = await _context.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId);
            if (ev == null) return null;

            var feedback = await _context.EventFeedbacks
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.EventId == eventId && f.UserId == userId);

            FeedbackViewDto? fv = null;
            if (feedback != null)
            {
                var user = await _context.Users.FindAsync(userId);
                fv = new FeedbackViewDto
                {
                    FeedbackId = feedback.Id,
                    Rating = feedback.Rating,
                    Comment = feedback.Comment,
                    UserName = user?.FullName ?? "Anonymous",
                    UserAvatarUrl = null,
                    CreatedAt = feedback.CreatedAt
                };
            }

            return new UserFeedbackForEventDto
            {
                EventId = ev.Id,
                EventTitle = ev.Title,
                EventEndDate = ev.EndDate,
                Feedback = fv
            };
        }
    }
}
