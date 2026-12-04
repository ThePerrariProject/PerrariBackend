using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Perrari.Domain.Entities.Clientes;
using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Security;
using Perrari.Domain.Entities.Ventas;

namespace Perrari.Infrastructure.Persistence.Configurations;

public class QuotationConfiguration : IEntityTypeConfiguration<Quotation>
{
    public void Configure(EntityTypeBuilder<Quotation> b)
    {
        b.ToTable("quotations", t =>
        {
            t.HasCheckConstraint("ck_quotations_status", "status IN ('ACTIVE','ACCEPTED','EXPIRED','CANCELLED')");
            t.HasCheckConstraint("ck_quotations_amounts", "total_amount > 0 AND down_payment >= 0 AND down_payment <= total_amount");
            t.HasCheckConstraint("ck_quotations_term", "term_months >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();

        b.Property(x => x.QuotationNumber).HasMaxLength(20).IsRequired();
        b.HasIndex(x => x.QuotationNumber).IsUnique();
        b.Property(x => x.TotalAmount).HasPrecision(12, 2);
        b.Property(x => x.DownPayment).HasPrecision(12, 2);
        b.Property(x => x.ValidUntil).HasColumnType("date");
        b.Property(x => x.Status).HasMaxLength(20).IsRequired().HasDefaultValue(QuotationStatuses.Active);

        b.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(x => x.ClientId);
        b.HasIndex(x => x.VehicleId);
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => x.Status);
    }
}

public class SaleConfiguration : IEntityTypeConfiguration<Sale>
{
    public void Configure(EntityTypeBuilder<Sale> b)
    {
        b.ToTable("sales", t =>
        {
            t.HasCheckConstraint("ck_sales_status", "status IN ('COMPLETED','PENDING_PAYMENT','CANCELLED')");
            t.HasCheckConstraint("ck_sales_payment_method", "payment_method IN ('CASH','TRANSFER','FINANCING','CARD')");
            t.HasCheckConstraint("ck_sales_amounts", "total_amount > 0 AND down_payment >= 0 AND down_payment <= total_amount");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();

        b.Property(x => x.SaleNumber).HasMaxLength(20).IsRequired();
        b.HasIndex(x => x.SaleNumber).IsUnique();
        b.Property(x => x.TotalAmount).HasPrecision(12, 2);
        b.Property(x => x.DownPayment).HasPrecision(12, 2);
        b.Property(x => x.PaymentMethod).HasMaxLength(20).IsRequired();
        b.Property(x => x.Status).HasMaxLength(20).IsRequired().HasDefaultValue(SaleStatuses.Completed);
        b.Property(x => x.CancellationReason).HasColumnType("text");
        b.Ignore(x => x.BalanceDue);

        b.HasOne<Quotation>().WithMany().HasForeignKey(x => x.QuotationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(x => x.ClientId);
        b.HasIndex(x => x.VehicleId);
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => x.Status);
        b.HasIndex(x => x.SaleDate);

        // Red de seguridad: un vehículo no puede tener dos ventas vigentes (las canceladas no cuentan). Si dos cierres chocan, el segundo da 409.
        b.HasIndex(x => x.VehicleId, "ux_sales_vehicle_active").HasDatabaseName("ux_sales_vehicle_active").IsUnique().HasFilter("status <> 'CANCELLED'");
    }
}
