using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SmartEvent.Application.Interfaces;
using SmartEvent.Domain.Entities;
using SmartEvent.Domain.Enums;
using SmartEvent.Infrastructure.Persistence;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SmartEvent.Infrastructure.Services
{
    public class FeedbackReminderService : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly TimeSpan _interval = TimeSpan.FromHours(1);

        public FeedbackReminderService(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await SendFeedbackReminders(stoppingToken);
                await Task.Delay(_interval, stoppingToken);
            }
        }

        private async Task SendFeedbackReminders(CancellationToken stoppingToken)
        {
            using var scope = _serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<SmartEventDbContext>();
            var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();

            var now = DateTime.UtcNow;

            // 1. Find events that ended within the last 24–48 hours
            var eligibleEvents = await context.Events
                .Where(e => e.EndDate <= now && e.EndDate >= now.AddDays(-2))
                .ToListAsync(stoppingToken);

            foreach (var ev in eligibleEvents)
            {
                // 2. Get all confirmed bookings for this event
                var bookings = await context.Bookings
                    .Where(b => b.EventId == ev.Id
                                && b.Status == BookingStatus.Confirmed
                                && b.FeedbackReminderSent == false) // only those NOT reminded yet
                    .Include(b => b.User)
                    .ToListAsync(stoppingToken);

                foreach (var booking in bookings)
                {
                    // 3. Ensure the user has NOT already submitted feedback
                    var hasFeedback = await context.EventFeedbacks
                        .AnyAsync(f => f.EventId == ev.Id && f.UserId == booking.UserId, stoppingToken);

                    if (hasFeedback)
                    {
                        // Mark as sent to avoid checking again, even though they already submitted
                        booking.FeedbackReminderSent = true;
                        booking.FeedbackReminderSentAt = now;
                        continue;
                    }

                    // 4. Send the real-time notification
                    await notificationService.SendNotificationAsync(
                        booking.UserId,
                        "Rate the event you attended",
                        $"Hi {booking.User.FullName}, please share your feedback for '{ev.Title}'.",
                        NotificationType.FeedbackReply
                    );

                    // 5. Mark reminder as sent
                    booking.FeedbackReminderSent = true;
                    booking.FeedbackReminderSentAt = now;
                }

                await context.SaveChangesAsync(stoppingToken);
            }
        }
    }
}
