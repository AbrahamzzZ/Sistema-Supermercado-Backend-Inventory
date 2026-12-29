using Domain.Model.Dto;
using Utilities.Shared;

namespace Infrastructure.Repository.InterfacesServices
{
    public interface IReservaStockService
    {
        Task<ApiResponse<object>> ReservarAsync(SolicitudReservaStock solicitud);
        Task<ApiResponse<object>> LiberarAsync(Guid idReserva);
    }
}
