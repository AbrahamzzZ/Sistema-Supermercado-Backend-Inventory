using Domain.Model.Dto;
using Infrastructure.Repository;
using Infrastructure.Repository.InterfacesRepository;
using Infrastructure.Repository.InterfacesServices;
using Infrastructure.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Utilities.Shared;

namespace Infrastructure.Services
{
    public class ReservaStockService : IReservaStockService
    {
        public const int MinutosExpiracionPorDefecto = 10;

        private readonly IReservaStockRepository _repository;
        private readonly ICurrentUserService _currentUser;
        private readonly ILogger<ReservaStockService> _logger;
        private readonly int _minutosExpiracion;

        public ReservaStockService(IReservaStockRepository repository, ICurrentUserService currentUser,
            IConfiguration configuration, ILogger<ReservaStockService> logger)
        {
            _repository = repository;
            _currentUser = currentUser;
            _logger = logger;
            var minutos = configuration.GetValue("Reservas:MinutosExpiracion", MinutosExpiracionPorDefecto);
            _minutosExpiracion = minutos > 0 ? minutos : MinutosExpiracionPorDefecto;
        }

        public async Task<ApiResponse<object>> ReservarAsync(SolicitudReservaStock solicitud)
        {
            var error = Validar(solicitud);
            if (error is not null)
            {
                _logger.LogWarning("Reserva de stock rechazada: {Motivo}", error);
                return new ApiResponse<object> { IsSuccess = false, Message = error };
            }

            try
            {
                await _repository.ReservarAsync(solicitud, _currentUser.IdUsuario, _minutosExpiracion);
            }
            catch (Exception ex) when (ErroresNegocioSql.EsErrorDeNegocio(ex, out var sqlEx))
            {
                _logger.LogWarning("Reserva {IdReserva} rechazada: {Motivo}", solicitud.IdReserva, sqlEx!.Message);
                return new ApiResponse<object> { IsSuccess = false, Message = sqlEx.Message };
            }

            _logger.LogInformation("Reserva {IdReserva} creada con {Items} productos (vence en {Minutos} min)",
                solicitud.IdReserva, solicitud.Items.Count, _minutosExpiracion);

            var cantidades = solicitud.Items.GroupBy(i => i.IdProducto).ToDictionary(g => g.Key, g => g.Sum(i => i.Cantidad));
            var precios = await _repository.ObtenerPreciosVentaAsync(cantidades.Keys.ToList());
            var data = new ReservaStockCreada
            {
                IdReserva = solicitud.IdReserva,
                Items = cantidades.Select(c => new PrecioReservado
                {
                    IdProducto = c.Key,
                    Cantidad = c.Value,
                    PrecioVenta = precios.GetValueOrDefault(c.Key)
                }).ToList()
            };
            return new ApiResponse<object> { IsSuccess = true, Message = "Stock reservado", Data = data };
        }

        public async Task<ApiResponse<object>> LiberarAsync(Guid idReserva)
        {
            if (idReserva == Guid.Empty)
                return new ApiResponse<object> { IsSuccess = false, Message = "La reserva es obligatoria" };

            var liberadas = await _repository.LiberarAsync(idReserva);
            if (liberadas > 0)
                _logger.LogInformation("Reserva {IdReserva} liberada: el stock volvió al inventario", idReserva);

            // Liberar es idempotente: si ya estaba liberada o confirmada no hay nada que hacer.
            return new ApiResponse<object>
            {
                IsSuccess = true,
                Message = liberadas > 0 ? "Reserva liberada" : "La reserva no estaba pendiente"
            };
        }

        private static string? Validar(SolicitudReservaStock? solicitud)
        {
            if (solicitud is null)
                return Mensajes.MESSAGE_NULL;
            if (solicitud.IdReserva == Guid.Empty)
                return "La reserva es obligatoria";
            if (string.IsNullOrWhiteSpace(solicitud.Referencia) || solicitud.Referencia.Length > 50)
                return "La referencia es obligatoria (máximo 50 caracteres)";
            if (solicitud.Items is not { Count: > 0 })
                return "La reserva debe tener al menos un producto";
            if (solicitud.Items.Any(i => i.IdProducto <= 0))
                return "Hay productos inválidos en la reserva";
            if (solicitud.Items.Any(i => i.Cantidad <= 0))
                return "Las cantidades deben ser mayores a cero";
            return null;
        }
    }
}
