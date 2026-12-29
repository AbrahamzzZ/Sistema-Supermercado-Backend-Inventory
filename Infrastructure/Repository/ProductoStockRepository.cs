using Domain.Context;
using Domain.Model.Dto;
using Infrastructure.Kafka;
using Infrastructure.Repository.InterfacesRepository;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace Infrastructure.Repository
{
    public class ProductoStockRepository : IProductoStockRepository
    {
        private readonly InventorySistemaSupermercadoContext _context;

        public ProductoStockRepository(InventorySistemaSupermercadoContext context)
        {
            _context = context;
        }

        /// <returns>1 si se aplicó; 0 si el evento ya se había aplicado antes.</returns>
        public async Task<int> RegistrarMovimientoAsync(ProductoMovimientoStock stock, int? idUsuario)
        {
            var duplicado = new SqlParameter("@Duplicado", SqlDbType.Bit) { Direction = ParameterDirection.Output };

            await _context.Database.ExecuteSqlRawAsync(
                "EXEC PA_REGISTRAR_MOVIMIENTO_STOCK @Id_Producto, @Tipo, @Cantidad, @Precio_Compra, @Precio_Venta, @Referencia, @Id_Usuario, @Id_Evento, @Topic, @Duplicado OUTPUT",
                new SqlParameter("@Id_Producto", stock.IdProducto),
                new SqlParameter("@Tipo", stock.Tipo ?? (object)DBNull.Value),
                new SqlParameter("@Cantidad", stock.Cantidad),
                new SqlParameter("@Precio_Compra", stock.PrecioCompra ?? (object)DBNull.Value),
                new SqlParameter("@Precio_Venta", stock.PrecioVenta ?? (object)DBNull.Value),
                new SqlParameter("@Referencia", stock.Referencia ?? (object)DBNull.Value),
                new SqlParameter("@Id_Usuario", idUsuario ?? (object)DBNull.Value),
                new SqlParameter("@Id_Evento", stock.IdEvento ?? (object)DBNull.Value),
                new SqlParameter("@Topic", KafkaTopics.MovimientosStock),
                duplicado
            );

            return duplicado.Value is true ? 0 : 1;
        }

        public async Task<ProductoStockDto?> ObtenerStockAsync(int idProducto)
        {
            return await _context.ProductoStocks
                .AsNoTracking()
                .Where(p => p.IdProducto == idProducto)
                .Select(p => new ProductoStockDto
                {
                    Id_Producto = p.IdProducto,
                    Stock = p.Stock,
                    Precio_Compra = p.PrecioCompra,
                    Precio_Venta = p.PrecioVenta
                })
                .FirstOrDefaultAsync();
        }

        public async Task<List<ProductoStockDto>> ListarStockAsync()
        {
            return await _context.ProductoStocks
                .AsNoTracking()
                .OrderBy(p => p.IdProducto)
                .Select(p => new ProductoStockDto
                {
                    Id_Producto = p.IdProducto,
                    Stock = p.Stock,
                    Precio_Compra = p.PrecioCompra,
                    Precio_Venta = p.PrecioVenta
                })
                .ToListAsync();
        }

        public async Task<List<HistorialPrecioDto>> ListarHistorialPreciosAsync(int idProducto)
        {
            return await _context.HistorialPrecios
                .AsNoTracking()
                .Where(h => h.IdProducto == idProducto)
                .OrderByDescending(h => h.FechaCreacion)
                .ThenByDescending(h => h.IdHistorialPrecio)
                .Select(h => new HistorialPrecioDto
                {
                    IdHistorialPrecio = h.IdHistorialPrecio,
                    IdProducto = h.IdProducto,
                    PrecioCompraAnterior = h.PrecioCompraAnterior,
                    PrecioCompraNuevo = h.PrecioCompraNuevo,
                    PrecioVentaAnterior = h.PrecioVentaAnterior,
                    PrecioVentaNuevo = h.PrecioVentaNuevo,
                    Referencia = h.Referencia,
                    Usuario_Creacion = h.IdUsuarioCreacion,
                    Fecha_Creacion = h.FechaCreacion
                })
                .ToListAsync();
        }
    }
}
