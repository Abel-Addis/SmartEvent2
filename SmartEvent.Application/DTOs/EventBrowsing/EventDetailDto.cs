using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SmartEvent.Application.DTOs.Event;

namespace SmartEvent.Application.DTOs.EventBrowsing
{
    public class EventDetailDto
    {
        public Guid EventId { get; set; }
        public string Title { get; set; } = null!;
        public string Description { get; set; } = null!;
        public string Venue { get; set; } = null!;
        public string Location { get; set; }
        public string OrganizerName { get; set; } = null!;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public decimal LowestTicketPrice { get; set; }
        public EventMediaDto? Media { get; set; }

        public List<TicketTypeDto> TicketTypes { get; set; } = new();

       

    }


}
