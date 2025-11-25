using SmartEvent.Domain.Entities;
using SmartEvent.Domain.Enums;

namespace SmartEvent.Application.Interfaces
{
    public interface INotificationService
    {
        Task SendNotificationAsync(Guid userId, string title, string message, NotificationType type);
        Task<List<Notification>> GetUserNotificationsAsync(Guid userId);
        Task MarkAsReadAsync(Guid notificationId);
    }
}
