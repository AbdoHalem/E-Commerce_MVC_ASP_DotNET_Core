using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;


namespace Entities.Models
{
    public enum OrderStatus
    {
        Pending = 1,
        Processing = 2,
        Shipped = 3,
        Delivered = 4,
        Cancelled = 5, AwaitingPayment = 6, PaymentReview = 7, Refunded = 8, RefundPending = 9
    }
    public class Order
    {
        [Key]
        public int Id { get; set; }
        [Timestamp]
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();
        [ForeignKey(nameof(User)), Required]
        public String UserId { get; set; }
        [ForeignKey(nameof(Address)), Required]
        public int ShippingAddressId { get; set; }
        public String OrderNumber { get; set; } // UK: Unique
        public OrderStatus Status { get; set; }
        public DateTime OrderDate { get; set; }
        public Decimal TotalAmount { get; set; }
        public PaymentAttempt? Payment { get; set; }
        public virtual ICollection<Order_Item> Items { get; set; } = new HashSet<Order_Item>();
        public virtual Address Address { get; set; }
        public virtual App_User User { get; set; }
    }
}
