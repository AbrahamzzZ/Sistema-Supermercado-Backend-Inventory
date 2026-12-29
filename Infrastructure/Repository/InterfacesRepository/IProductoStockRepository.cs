using Domain.Model.Dto;

namespace Infrastructure.Repository.InterfacesRepository
{
    public interface IProductoStockRepository
    {
        /// <returns>1 si se aplicó; 0 si el evento ya se había aplicado antes.</returns>
        Task<int> RegistrarMovimientoAsync(ProductoMovimientoStock stock, int? idUsuario);

        Task<List<ProductoStockDto>> ListarStockAsync();

        Task<ProductoStockDto?> ObtenerStockAsync(int idProducto);

        Task<List<HistorialPrecioDto>> ListarHistorialPreciosAsync(int idProducto);
    }
}
