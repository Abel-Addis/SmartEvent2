using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartEvent.Application.Interfaces;
using SmartEvent.Domain.Entities;
using SmartEvent.Domain.Enums;
using SmartEvent.Infrastructure.Persistence;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;


namespace SmartEvent.Infrastructure.BackgroundServices
{
    public class PaymentReminderService : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<PaymentReminderService> _logger;
        private readonly TimeSpan _checkInterval = TimeSpan.FromMinutes(30); // run every 30 min
      

        public PaymentReminderService(IServiceProvider serviceProvider, ILogger<PaymentReminderService> logger)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
            
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("✅ Payment Reminder Service started.");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await SendPendingPaymentRemindersAsync(stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "❌ Error in PaymentReminderService.");
                }

                await Task.Delay(_checkInterval, stoppingToken);
            }
        }

        private async Task SendPendingPaymentRemindersAsync(CancellationToken token)
        {
            using var scope = _serviceProvider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<SmartEventDbContext>();
            var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
            var notifcationservice = scope.ServiceProvider.GetRequiredService<INotificationService>();

            // Get unpaid payments older than 30 min and no reminder sent
            var threshold = DateTime.UtcNow.AddMinutes(-30);
            var unpaidPayments = await dbContext.Payments
                .AsNoTracking()
                .Where(p => p.Status == PaymentStatus.Pending
                            && !p.ReminderSent
                            && p.CreatedAt <= threshold)
                .ToListAsync(token);

            if (!unpaidPayments.Any()) return;

            foreach (var payment in unpaidPayments)
            {
                try
                {
                    string subject = "⏰ Reminder: Complete Your Event Payment";
                    string body = $@"
                        <h3>Hi {payment.PayerName},</h3>
                        <p>This is a friendly reminder that your payment for the event is still pending.</p>
                        <p>Please complete your payment soon to confirm your booking.</p>
                        <a href='{payment.ChapaCheckoutUrl}' style='color:white;background:#007bff;padding:10px 15px;border-radius:5px;text-decoration:none;'>Complete Payment</a>
                        <p>Thank you,<br/>SmartEvent Team</p>";

                    await emailService.SendEmailAsync(payment.PayerEmail, subject, body);

                    //realtime notification 

                  await notifcationservice.SendNotificationAsync(payment.Booking.UserId, "Payment Reminder", $"Your payment for booking {payment.Booking.Event.Title} is still pending. Please complete it soon.", NotificationType.PaymentReminder);

                    // Update reminder flag efficiently
                    var entity = new Payment { Id = payment.Id, ReminderSent = true, ReminderSentAt = DateTime.UtcNow };
                    dbContext.Payments.Attach(entity);
                    dbContext.Entry(entity).Property(p => p.ReminderSent).IsModified = true;
                    dbContext.Entry(entity).Property(p => p.ReminderSentAt).IsModified = true;

                    await dbContext.SaveChangesAsync(token);
                    _logger.LogInformation($"📧 Reminder sent to {payment.PayerEmail}");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, $"Error sending reminder for payment {payment.Id}");
                }
            }
        }
    }
}
