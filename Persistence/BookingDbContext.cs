using CounselingBooking.Models;
using Microsoft.EntityFrameworkCore;

namespace CounselingBooking.Persistence;

public class BookingDbContext(DbContextOptions<BookingDbContext> options) : DbContext(options)
{
    public DbSet<Counselor> Counselors => Set<Counselor>();
    public DbSet<AvailabilitySlot> Slots => Set<AvailabilitySlot>();
    public DbSet<Booking> Bookings => Set<Booking>();

    /// <summary>讀取時段並鎖住該列，直到目前的交易結束。必須在交易裡使用。</summary>
    public IQueryable<AvailabilitySlot> LockSlot(int id) =>
        Slots.FromSql($"""SELECT * FROM "Slots" WHERE "Id" = {id} FOR UPDATE""");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var counselor = modelBuilder.Entity<Counselor>();
        counselor.Property(c => c.Name).HasMaxLength(60).IsRequired();
        counselor.Property(c => c.Specialty).HasMaxLength(100).IsRequired();

        var slot = modelBuilder.Entity<AvailabilitySlot>();
        slot.HasOne(s => s.Counselor).WithMany().HasForeignKey(s => s.CounselorId).OnDelete(DeleteBehavior.Restrict);
        slot.HasIndex(s => new { s.CounselorId, s.StartAt }).IsUnique();
        slot.Property(s => s.StartAt).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        slot.Property(s => s.EndAt).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        var booking = modelBuilder.Entity<Booking>();
        booking.HasOne(b => b.Slot).WithMany().HasForeignKey(b => b.SlotId).OnDelete(DeleteBehavior.Restrict);
        booking.HasIndex(b => b.Reference).IsUnique();
        // 即使兩個請求同時通過畫面上的檢查，資料庫也只允許一筆有效預約占用同一時段。
        booking.HasIndex(b => b.SlotId).IsUnique().HasFilter("\"Status\" IN ('confirmed', 'completed')");
        booking.Property(b => b.Reference).HasMaxLength(40).IsRequired();
        booking.Property(b => b.Name).HasMaxLength(40).IsRequired();
        booking.Property(b => b.Phone).HasMaxLength(10).IsRequired();
        booking.Property(b => b.Email).HasMaxLength(120);
        booking.Property(b => b.Service).HasMaxLength(20).IsRequired();
        booking.Property(b => b.Status).HasMaxLength(20).IsRequired();
        booking.Property(b => b.ManagementTokenHash).HasMaxLength(64).IsRequired();
        booking.Property(b => b.InternalNotes).HasMaxLength(1000).IsRequired();
        booking.Property(b => b.Version).IsConcurrencyToken();
        booking.Property(b => b.CreatedAt).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        booking.Property(b => b.UpdatedAt).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
    }
}
