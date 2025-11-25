using Microsoft.EntityFrameworkCore;
using SmartEvent.Application.DTOs.Booking;
using SmartEvent.Application.Helpers.EmailTemplates;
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
    public class BookingService : IBookingService
    {
        private readonly SmartEventDbContext _context;
        private readonly IPricingService _pricingService;
        private readonly ITicketService _ticketService;
        private readonly IEmailService _emailService;
        private readonly INotificationService _notificationService;

        public BookingService(SmartEventDbContext context, IPricingService pricingService, 
            ITicketService ticketService, 
            IEmailService emailService, 
            INotificationService notificationService)
        {
            _context = context;
            _pricingService = pricingService;
            _ticketService = ticketService;
            _emailService = emailService;
            _notificationService = notificationService;
        }

        public async Task<BookingResultDto> CreateBookingAsync(BookingCreateDto dto ,Guid userId)
        {
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            if (dto.Tickets == null || !dto.Tickets.Any())
                throw new ArgumentException("At least one ticket must be included in the booking.");

            var eventEntity = await _context.Events
                .Include(e => e.TicketTypes)
                    .ThenInclude(t => t.PricingRules)
                .FirstOrDefaultAsync(e => e.Id == dto.EventId);

            if (eventEntity == null)
                throw new KeyNotFoundException("Event not found.");

            if (eventEntity.Status != EventStatus.Published)
                throw new InvalidOperationException("Event is not available for booking.");

            if (eventEntity.EndDate < DateTime.UtcNow)
                throw new InvalidOperationException("Cannot book an event that has already ended.");

            // Check total capacity
            int ticketsAlreadyBooked = await _context.Tickets
                .Where(t => t.EventId == dto.EventId && t.Status != TicketStatus.Cancelled)
                .CountAsync();

            int requestedTickets = dto.Tickets.Sum(t => t.Quantity); 
            if (ticketsAlreadyBooked + requestedTickets > eventEntity.TotalCapacity)
                throw new InvalidOperationException("Not enough tickets available for this event.");

            // Check for unpaid previous booking
            bool hasUnpaidBooking = await _context.Bookings
                .Include(b => b.Payments)
                .Where(b => b.EventId == dto.EventId && b.UserId == userId)
                .AnyAsync(b => b.Status == BookingStatus.Pending &&
                               (b.Payments.All(p => p.Status != PaymentStatus.Paid) || !b.Payments.Any()));

            if (hasUnpaidBooking)
                throw new InvalidOperationException("You already have an unpaid booking for this event. Please complete payment first.");

            using var transaction = await _context.Database.BeginTransactionAsync();

            try
            {
                var booking = new Booking
                {
                    Id = Guid.NewGuid(),
                    EventId = dto.EventId,
                    UserId =userId,
                    BookingDate = DateTime.UtcNow,
                    Status = BookingStatus.Pending,
                    TotalAmount = 0
                };

                _context.Bookings.Add(booking);
                await _context.SaveChangesAsync();

                // Call TicketService 
                var tickets = await _ticketService.CreateTicketsAsync(booking, dto.Tickets);

                booking.TotalAmount = tickets.Sum(t => t.Price);
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();

                return new BookingResultDto
                {
                    BookingId = booking.Id,
                    BookingDate = booking.BookingDate,
                    TotalAmount = booking.TotalAmount,
                    Tickets = tickets.Select(t => new TicketViewDto
                    {
                        TicketId = t.Id,
                        TicketTypeName = eventEntity.TicketTypes.First(x => x.Id == t.TicketTypeId).Name,
                        HolderName = t.HolderName,
                        HolderPhone = t.HolderPhone,
                        Price = t.Price,
                        Status = t.Status.ToString(),
                        QrCode = t.QrCode
                    }).ToList()
                };
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }


        public async Task<List<BookingSummaryDto>> GetUserBookingsAsync(Guid userId)
        {
            var bookings = await _context.Bookings
                .Include(b => b.Event)
                .Include(b => b.Tickets)
                .Where(b => b.UserId == userId)
                .OrderByDescending(b => b.BookingDate)
                .AsNoTracking()
                .ToListAsync();

            var result = new List<BookingSummaryDto>(bookings.Count);

            foreach (var booking in bookings)
            {
                var ticketsDto = await _ticketService.GetTicketsForBookingAsync(booking);
                var total = ticketsDto.Sum(t => t.Price);

                result.Add(new BookingSummaryDto
                {
                    BookingId = booking.Id,
                    EventTitle = booking.Event.Title,
                    BookingDate = booking.BookingDate,
                    TotalAmount = total,
                    Status = booking.Status.ToString(),
                    IsFreeEvent = total == 0,
                    Tickets = ticketsDto
                });
            }

            return result;
        }

        public async Task<BookingSummaryDto?> GetBookingByIdAsync(Guid bookingId)
        {
            var booking = await _context.Bookings
                .Include(b => b.Event)
                .Include(b => b.Tickets)
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.Id == bookingId);

            if (booking == null)
                return null;

            var ticketsDto = await _ticketService.GetTicketsForBookingAsync(booking);
            var total = ticketsDto.Sum(t => t.Price);

            return new BookingSummaryDto
            {
                BookingId = booking.Id,
                EventTitle = booking.Event.Title,
                BookingDate = booking.BookingDate,
                TotalAmount = total,
                Status = booking.Status.ToString(),
                IsFreeEvent = total == 0,
                Tickets = ticketsDto
            };
        }

        public async Task<bool> CancelBookingAsync(Guid bookingId, Guid userId)
        {
            var booking = await _context.Bookings
                .Include(b => b.Tickets)
                .FirstOrDefaultAsync(b => b.Id == bookingId && b.UserId == userId);

            if (booking == null)
                throw new KeyNotFoundException("Booking not found.");

            if (booking.Status == BookingStatus.Confirmed)
                throw new InvalidOperationException("Confirmed bookings cannot be cancelled.");

            booking.Status = BookingStatus.Cancelled;
            await _ticketService.CancelTicketsAsync(booking);

            await _context.SaveChangesAsync();
            return true;
        }


        public async Task SendBookingConfirmationEmailAsync(Booking booking)
        {
            if (booking == null || booking.User == null || booking.Event == null)
                return;

            string bookingLink = $"https://smartevent.com/bookings/{booking.Id}";

            string htmlBody = BookingTemplateHelper.GetBookingConfirmationHtml(
                userName: booking.User.FullName,
                eventName: booking.Event.Title,
                eventDate: booking.Event.StartDate,
                eventLocation: booking.Event.Location,
                totalAmount: booking.TotalAmount,
                //bookingId: booking.Id,
                bookingLink: bookingLink
            );


            //TODO: realtime notfication _notificationservice.sendnotification()


            string subject = $"Booking Confirmed: {booking.Event.Title}";

            await _emailService.SendEmailAsync(booking.User.Email, subject, htmlBody);
        }


    }
}