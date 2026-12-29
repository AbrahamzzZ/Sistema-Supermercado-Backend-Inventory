using Domain.Context;
using Domain.Model.Dto;
using Infrastructure.Repository.InterfacesRepository;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Text.Json;

namespace Infrastructure.Repository
{
    public class ReservaStockRepository : IReservaStockRepository
    {
        private readonly InventorySistemaSupermercadoContext _context;

        public ReservaStockRepository(InventorySistemaSupermercadoContext context)
        {
            _context = context;
        }

        public async Task ReservarAsync(SolicitudReservaStock solicitud, int? idUsuario, int minutosExpiracion)
        {
            var items = JsonSerializer.Serialize(solicitud.Items.Select(i => new { idProducto = i.IdProducto, cantidad = i.Cantidad }));

            await _context.Database.ExecuteSqlRawAsync(
                "EXEC PA_RESERVAR_STOCK @Id_Reserva, @Referencia, @Id_Usuario, @Minutos, @Items",
                new SqlParameter("@Id_Reserva", solicitud.IdReserva),
                new SqlParameter("@Referencia", solicitud.Referencia),
                new SqlParameter("@Id_Usuario", idUsuario ?? (object)DBNull.Value),
                new SqlParameter("@Minutos", minutosExpiracion),
                new SqlParameter("@Items", SqlDbType.NVarChar, -1) { Value = items });
        }

        public Task<Dictionary<int, decimal?>> ObtenerPreciosVentaAsync(IReadOnlyCollection<int> idsProducto) =>
            _context.ProductoStocks
                .AsNoTracking()
                .Where(p => idsProducto.Contains(p.IdProducto))
                .ToDictionaryAsync(p => p.IdProducto, p => p.PrecioVenta);

        public async Task<ResultadoConfirmacionReserva> ConfirmarAsync(ConfirmacionReservaStock confirmacion, string topic)
        {
            var duplicado = new SqlParameter("@Duplicado", SqlDbType.Bit) { Direction = ParameterDirection.Output };
            var estadoAnterior = new SqlParameter("@Estado_Anterior", SqlDbType.VarChar, 20) { Direction = ParameterDirection.Output };

            await _context.Database.ExecuteSqlRawAsync(
                "EXEC PA_CONFIRMAR_RESERVA @Id_Reserva, @Id_Evento, @Topic, @Id_Usuario, @Duplicado OUTPUT, @Estado_Anterior OUTPUT",
                new SqlParameter("@Id_Reserva", confirmacion.IdReserva),
                new SqlParameter("@Id_Evento", confirmacion.IdEvento),
                new SqlParameter("@Topic", topic),
                new SqlParameter("@Id_Usuario", confirmacion.IdUsuario ?? (object)DBNull.Value),
                duplicado,
                estadoAnterior);

            return new ResultadoConfirmacionReserva
            {
                Duplicado = duplicado.Value is true,
                EstadoAnterior = estadoAnterior.Value as string
            };
        }

        public async Task<int> LiberarAsync(Guid? idReserva, int lote = 100)
        {
            var liberadas = new SqlParameter("@Liberadas", SqlDbType.Int) { Direction = ParameterDirection.Output };

            await _context.Database.ExecuteSqlRawAsync(
                "EXEC PA_LIBERAR_RESERVAS @Id_Reserva, @Lote, @Liberadas OUTPUT",
                new SqlParameter("@Id_Reserva", idReserva ?? (object)DBNull.Value),
                new SqlParameter("@Lote", lote),
                liberadas);

            return liberadas.Value is int n ? n : 0;
        }
    }
}
