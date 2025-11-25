using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SmartEvent.Application.DTOs.Payment;
using SmartEvent.Application.Interfaces;
using SmartEvent.Domain.Entities;
using SmartEvent.Domain.Enums;
using SmartEvent.Infrastructure.Persistence;
using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace SmartEvent.Infrastructure.Services
{
    public class PaymentService : IPaymentService
    {
        private readonly SmartEventDbContext _context;
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly ITicketService _ticketService;
        private readonly IBookingService _bookingService;
        private readonly INotificationService _notificationService;
        public PaymentService(
            SmartEventDbContext context,
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            ITicketService ticketService,
            IBookingService bookingService,
            INotificationService notificationService)
        {
            _context = context;
            _httpClient = httpClientFactory.CreateClient();
            _configuration = configuration;
            _ticketService = ticketService;
            _bookingService = bookingService;
            _notificationService = notificationService;
        }

        public async Task<PaymentResultDto> InitializePaymentAsync(InitializePaymentRequest request)
        {
            // Load booking with existing payment (tracking enabled)
            var booking = await _context.Bookings
                .Include(b => b.Payments)
                .FirstOrDefaultAsync(b => b.Id == request.BookingId)
                ?? throw new KeyNotFoundException("Booking not found.");

            if (booking.Status != BookingStatus.Pending)
                throw new InvalidOperationException("Booking is not pending payment.");

            //  Prevent duplicate pending payments
            var existingPending = booking.Payments
                .FirstOrDefault(p => p.Status == PaymentStatus.Pending || p.Status == PaymentStatus.Paid);

            if (existingPending != null)
            {
                // If payment already initialized, just return existing payment link
                return new PaymentResultDto
                {
                    PaymentId = existingPending.Id,
                    CheckoutUrl = existingPending.ChapaCheckoutUrl,
                    PaymentReference = existingPending.PaymentReference,
                    Status = existingPending.Status
                };
            }

            var txRef = Guid.NewGuid().ToString();
            var callbackUrl = _configuration["Chapa:CallbackUrl"];

            var chapaRequest = new
            {
                amount = request.Amount,
                currency = "ETB",
                email = request.Email,
                first_name = request.FullName,
                phone_number = request.PhoneNumber,
                tx_ref = txRef,
                callback_url = callbackUrl
            };

            var apiKey = _configuration["Chapa:SecretKey"];
            _httpClient.DefaultRequestHeaders.Clear();
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            // Small transaction ensures safe creation under concurrency
            using var transaction = await _context.Database.BeginTransactionAsync();

            var response = await _httpClient.PostAsJsonAsync("https://api.chapa.co/v1/transaction/initialize", chapaRequest);
            var content = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Chapa init failed: {content}");

            var chapaResponse = JsonSerializer.Deserialize<ChapaInitResponse>(content,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidOperationException("Failed to parse Chapa response.");

            var payment = new Payment
            {
                Id = Guid.NewGuid(),
                BookingId = booking.Id,
                Amount = request.Amount,
                Status = PaymentStatus.Pending,
                PaymentReference = txRef,
                ChapaCheckoutUrl = chapaResponse.Data.CheckoutUrl,
                PayerName = request.FullName,
                PayerEmail = request.Email,
                PayerPhone = request.PhoneNumber,
                CreatedAt = DateTime.UtcNow
            };

            _context.Payments.Add(payment);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return new PaymentResultDto
            {
                PaymentId = payment.Id,
                CheckoutUrl = payment.ChapaCheckoutUrl,
                PaymentReference = payment.PaymentReference,
                Status = payment.Status
            };
        }


        public async Task<bool> VerifyPaymentAsync(string transactionReference)
        {
            // Load payment with related entities (tracking enabled)
            var payment = await _context.Payments
                .Include(p => p.Booking)
                    .ThenInclude(b => b.Tickets)
                .Include(p => p.Booking)
                    .ThenInclude(b => b.Event)
                .Include(p => p.Booking)
                    .ThenInclude(b => b.User)
                .FirstOrDefaultAsync(p => p.PaymentReference == transactionReference);

            if (payment == null)
                throw new KeyNotFoundException("Payment reference not found.");

            // Avoid duplicate verification for already processed payments
            if (payment.Status == PaymentStatus.Paid)
                return true;

            // Call Chapa verify endpoint
            var apiKey = _configuration["Chapa:SecretKey"];
            _httpClient.DefaultRequestHeaders.Clear();
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            var response = await _httpClient.GetFromJsonAsync<ChapaVerifyResponse>(
                $"https://api.chapa.co/v1/transaction/verify/{transactionReference}");

            if (response == null || response.Status?.ToLower() != "success" || response.Data?.Status?.ToLower() != "success")
            {
                payment.Status = PaymentStatus.Failed;
                await _context.SaveChangesAsync();
                return false;
            }

            // Begin atomic transaction
            using var transaction = await _context.Database.BeginTransactionAsync();

            try
            {
                // Update payment info
                payment.Status = PaymentStatus.Paid;
                payment.PaidAt = DateTime.UtcNow;

                // Update related booking & tickets
                if (payment.Booking != null)
                {
                    payment.Booking.Status = BookingStatus.Confirmed;

                    await _ticketService.UpdateTicketsStatusAsync(
                        payment.Booking.Id, TicketStatus.Reserved);
                }

                // Save all changes atomically
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }

            //  Send confirmation email *after* commit (don’t affect DB consistency)
            _ = Task.Run(async () =>
            {
                try
                {
                    await _bookingService.SendBookingConfirmationEmailAsync(payment.Booking);

                    await _notificationService.SendNotificationAsync(payment.Booking.UserId,
                        "Payment Successful",
                        $"Your payment for booking {payment.Booking.Event.Title} has been received successfully.",
                        NotificationType.BookingConfirmed);
                }
                catch (Exception ex)
                {
                    // TODO: log email failure (don’t throw)
                    Console.WriteLine($"Email send failed: {ex.Message}");
                }
            });

            return true;
        }

    }
}
