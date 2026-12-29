using Domain.Model.Dto;

namespace Infrastructure.Repository.InterfacesRepository
{
    public interface IReservaStockRepository
    {
        Task ReservarAsync(SolicitudReservaStock solicitud, int? idUsuario, int minutosExpiracion);
        Task<Dictionary<int, decimal?>> ObtenerPreciosVentaAsync(IReadOnlyCollection<int> idsProducto);
        Task<ResultadoConfirmacionReserva> ConfirmarAsync(ConfirmacionReservaStock confirmacion, string topic);

        Task<int> LiberarAsync(Guid? idReserva, int lote = 100);
    }
}
