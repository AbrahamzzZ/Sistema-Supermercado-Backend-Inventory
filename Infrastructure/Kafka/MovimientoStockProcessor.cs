using Domain.Model;
using Domain.Model.Dto;
using FluentValidation;
using Infrastructure.Repository;
using Infrastructure.Repository.InterfacesRepository;
using Microsoft.Extensions.Logging;
using Serilog.Context;
using System.Text.Json;

namespace Infrastructure.Kafka
{
    public enum ResultadoMovimiento
    {
        Registrado,
        /// <summary>El evento ya se había aplicado (Kafka lo entregó otra vez): no se toca el stock.</summary>
        Duplicado,
        /// <summary>El mensaje nunca va a poder aplicarse (JSON roto, validación o regla de negocio): va a la DLQ.</summary>
        Descartado
    }

    public class MovimientoStockProcessor
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        private readonly IValidator<ProductoMovimientoStock> _validator;
        private readonly IProductoStockRepository _repository;
        private readonly IReservaStockRepository _reservas;
        private readonly ILogger<MovimientoStockProcessor> _logger;

        public MovimientoStockProcessor(IValidator<ProductoMovimientoStock> validator, IProductoStockRepository repository,
            IReservaStockRepository reservas, ILogger<MovimientoStockProcessor> logger)
        {
            _validator = validator;
            _repository = repository;
            _reservas = reservas;
            _logger = logger;
        }

        /// <summary>Decide qué hacer según el topic del que llegó el mensaje.</summary>
        public Task<ResultadoMovimiento> ProcesarAsync(string topic, string json)
        {
            switch (topic)
            {
                case KafkaTopics.MovimientosStock:
                    return ProcesarAsync(json);
                case KafkaTopics.ReservasStock:
                    return ProcesarConfirmacionReservaAsync(json);
                default:
                    _logger.LogWarning("Mensaje de un topic desconocido descartado: {Topic}", topic);
                    return Task.FromResult(ResultadoMovimiento.Descartado);
            }
        }

        /// <summary>Topic movimientos-stock: ENTRADA/SALIDA/AJUSTE de un producto.</summary>
        public async Task<ResultadoMovimiento> ProcesarAsync(string json)
        {
            var movimiento = Leer<ProductoMovimientoStock>(json);
            if (movimiento is null)
                return ResultadoMovimiento.Descartado;

            using (LogContext.PushProperty("IdUsuario", movimiento.IdUsuario))
            using (LogContext.PushProperty("IdEvento", movimiento.IdEvento))
            {
                var validacion = await _validator.ValidateAsync(movimiento);
                if (!validacion.IsValid)
                {
                    _logger.LogWarning("Movimiento descartado por validación: {Errores}",
                        string.Join(" | ", validacion.Errors.Select(e => e.ErrorMessage)));
                    return ResultadoMovimiento.Descartado;
                }

                int aplicados;
                try
                {
                    aplicados = await _repository.RegistrarMovimientoAsync(movimiento, movimiento.IdUsuario);
                }
                catch (Exception ex) when (ErroresNegocioSql.EsErrorDeNegocio(ex, out var sqlEx))
                {
                    _logger.LogWarning("Movimiento {Tipo} descartado para el producto {IdProducto} (cantidad {Cantidad}): {Motivo}",
                        movimiento.Tipo, movimiento.IdProducto, movimiento.Cantidad, sqlEx!.Message);
                    return ResultadoMovimiento.Descartado;
                }

                if (aplicados == 0)
                {
                    _logger.LogInformation("Evento {IdEvento} repetido: el movimiento ya estaba aplicado, se ignora", movimiento.IdEvento);
                    return ResultadoMovimiento.Duplicado;
                }

                _logger.LogInformation("Movimiento {Tipo} registrado: producto {IdProducto}, cantidad {Cantidad}",
                    movimiento.Tipo, movimiento.IdProducto, movimiento.Cantidad);
                return ResultadoMovimiento.Registrado;
            }
        }

        /// <summary>Topic reservas-stock: la venta se guardó en Order, la reserva pasa a definitiva.</summary>
        public async Task<ResultadoMovimiento> ProcesarConfirmacionReservaAsync(string json)
        {
            var confirmacion = Leer<ConfirmacionReservaStock>(json);
            if (confirmacion is null)
                return ResultadoMovimiento.Descartado;

            if (confirmacion.IdEvento == Guid.Empty || confirmacion.IdReserva == Guid.Empty)
            {
                _logger.LogWarning("Confirmación sin IdEvento o IdReserva descartada: {Json}", json);
                return ResultadoMovimiento.Descartado;
            }

            using (LogContext.PushProperty("IdUsuario", confirmacion.IdUsuario))
            using (LogContext.PushProperty("IdEvento", confirmacion.IdEvento))
            {
                ResultadoConfirmacionReserva resultado;
                try
                {
                    resultado = await _reservas.ConfirmarAsync(confirmacion, KafkaTopics.ReservasStock);
                }
                catch (Exception ex) when (ErroresNegocioSql.EsErrorDeNegocio(ex, out var sqlEx))
                {
                    _logger.LogWarning("Confirmación de la reserva {IdReserva} descartada: {Motivo}", confirmacion.IdReserva, sqlEx!.Message);
                    return ResultadoMovimiento.Descartado;
                }

                if (resultado.Duplicado)
                {
                    _logger.LogInformation("Evento {IdEvento} repetido: la reserva {IdReserva} ya estaba confirmada",
                        confirmacion.IdEvento, confirmacion.IdReserva);
                    return ResultadoMovimiento.Duplicado;
                }

                if (resultado.EstadoAnterior == ReservaStock.Liberada)
                    _logger.LogWarning("La reserva {IdReserva} había vencido y se confirmó tarde: el stock se descontó de nuevo y puede quedar negativo",
                        confirmacion.IdReserva);
                else
                    _logger.LogInformation("Reserva {IdReserva} confirmada", confirmacion.IdReserva);

                return ResultadoMovimiento.Registrado;
            }
        }

        private T? Leer<T>(string json) where T : class
        {
            try
            {
                var valor = JsonSerializer.Deserialize<T>(json, JsonOptions);
                if (valor is null)
                    _logger.LogWarning("Mensaje vacío descartado");
                return valor;
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Mensaje con JSON inválido descartado: {Json}", json);
                return null;
            }
        }
    }
}
