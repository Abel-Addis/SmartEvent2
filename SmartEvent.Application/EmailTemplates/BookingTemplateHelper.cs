using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SmartEvent.Application.Helpers.EmailTemplates
{
    public static class BookingTemplateHelper
    {
        public static string GetBookingConfirmationHtml(
            string userName,
            string eventName,
            DateTime eventDate,
            string eventLocation,
            decimal totalAmount,
           
            string bookingLink)
        {
            return $@"
                <h2>Booking Confirmation</h2>
                <p>Dear {userName},</p>
                <p>Your booking for <strong>{eventName}</strong> is confirmed!</p>
                <p><strong>Date:</strong> {eventDate:MMMM dd, yyyy}</p>
                <p><strong>Location:</strong> {eventLocation}</p>
                <p><strong>Total Paid:</strong> {totalAmount:C}</p>
               
                <br/>
                <p>We look forward to seeing you at the event!</p>
                <p>— SmartEvent Team</p>
                <p><a href=""{bookingLink}"">View My Tickets</a></p>
            ";
        }
    }
}

