using Domain.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Domain.Context.Configuration
{
    public class ReservaStockConfiguration : IEntityTypeConfiguration<ReservaStock>
    {
        public void Configure(EntityTypeBuilder<ReservaStock> builder)
        {
            builder.ToTable("RESERVA_STOCK", t =>
                t.HasCheckConstraint("CK_RESERVA_STOCK_ESTADO", "ESTADO IN ('PENDIENTE', 'CONFIRMADA', 'LIBERADA')"));
            builder.HasKey(e => e.IdReserva);

            builder.Property(e => e.IdReserva).HasColumnName("ID_RESERVA").ValueGeneratedNever();
            builder.Property(e => e.Referencia).HasMaxLength(50).IsUnicode(false).HasColumnName("REFERENCIA");
            builder.Property(e => e.Estado).HasMaxLength(20).IsUnicode(false).HasColumnName("ESTADO");
            builder.Property(e => e.IdUsuario).HasColumnName("ID_USUARIO");
            builder.Property(e => e.FechaCreacion)
                .HasColumnType("datetime2")
                .HasDefaultValueSql("(sysutcdatetime())")
                .HasColumnName("FECHA_CREACION");
            builder.Property(e => e.FechaExpira).HasColumnType("datetime2").HasColumnName("FECHA_EXPIRA");
            builder.Property(e => e.FechaCierre).HasColumnType("datetime2").HasColumnName("FECHA_CIERRE");

            // El liberador de reservas vencidas busca por estado y vencimiento
            builder.HasIndex(e => new { e.Estado, e.FechaExpira }, "IX_RESERVA_STOCK_ESTADO_EXPIRA");

            builder.HasMany(e => e.Detalles)
                .WithOne()
                .HasForeignKey(d => d.IdReserva)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }

    public class ReservaStockDetalleConfiguration : IEntityTypeConfiguration<ReservaStockDetalle>
    {
        public void Configure(EntityTypeBuilder<ReservaStockDetalle> builder)
        {
            builder.ToTable("RESERVA_STOCK_DETALLE", t =>
                t.HasCheckConstraint("CK_RESERVA_STOCK_DETALLE_CANTIDAD", "CANTIDAD > 0"));
            builder.HasKey(e => new { e.IdReserva, e.IdProducto });

            builder.Property(e => e.IdReserva).HasColumnName("ID_RESERVA");
            builder.Property(e => e.IdProducto).HasColumnName("ID_PRODUCTO");
            builder.Property(e => e.Cantidad).HasColumnName("CANTIDAD");
        }
    }

    public class MensajeProcesadoConfiguration : IEntityTypeConfiguration<MensajeProcesado>
    {
        public void Configure(EntityTypeBuilder<MensajeProcesado> builder)
        {
            builder.ToTable("MENSAJE_PROCESADO");
            builder.HasKey(e => e.IdEvento);

            builder.Property(e => e.IdEvento).HasColumnName("ID_EVENTO").ValueGeneratedNever();
            builder.Property(e => e.Topic).HasMaxLength(100).IsUnicode(false).HasColumnName("TOPIC");
            builder.Property(e => e.FechaProcesado)
                .HasColumnType("datetime2")
                .HasDefaultValueSql("(sysutcdatetime())")
                .HasColumnName("FECHA_PROCESADO");
        }
    }
}
