using Confluent.Kafka;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Kafka
{
    public enum AccionTrasProcesar
    {
        Confirmar,
        Reintentar
    }

    public sealed class ManejadorMensajes
    {
        public const string MotivoDescartado = "Descartado: el mensaje no se puede aplicar (JSON inválido, validación o regla de negocio). Revisar los logs con el CorrelationId.";

        private readonly Func<string, string, Task<ResultadoMovimiento>> _procesar;
        private readonly IDlqPublisher _dlq;
        private readonly PoliticaReintentos _reintentos;
        private readonly ILogger _logger;

        public ManejadorMensajes(Func<string, string, Task<ResultadoMovimiento>> procesar, IDlqPublisher dlq,
            PoliticaReintentos reintentos, ILogger logger)
        {
            _procesar = procesar;
            _dlq = dlq;
            _reintentos = reintentos;
            _logger = logger;
        }

        public async Task<AccionTrasProcesar> ManejarAsync(ConsumeResult<string, string> mensaje, CancellationToken cancellationToken)
        {
            var posicion = mensaje.TopicPartitionOffset;
            try
            {
                var resultado = await _procesar(mensaje.Topic, mensaje.Message.Value ?? string.Empty);
                if (resultado == ResultadoMovimiento.Descartado)
                    await _dlq.PublicarAsync(mensaje, MotivoDescartado, cancellationToken);

                _reintentos.Olvidar(posicion);
                return AccionTrasProcesar.Confirmar;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var intentos = _reintentos.RegistrarFallo(posicion);
                if (intentos < _reintentos.MaxIntentos)
                {
                    _logger.LogError(ex, "Error técnico procesando {Posicion} (intento {Intento} de {Max}). Se reintentará.",
                        posicion, intentos, _reintentos.MaxIntentos);
                    return AccionTrasProcesar.Reintentar;
                }

                return await EnviarADlqTrasAgotarAsync(mensaje, ex, intentos, cancellationToken);
            }
        }

        private async Task<AccionTrasProcesar> EnviarADlqTrasAgotarAsync(ConsumeResult<string, string> mensaje, Exception error,
            int intentos, CancellationToken cancellationToken)
        {
            try
            {
                await _dlq.PublicarAsync(mensaje, $"Error técnico tras {intentos} intentos: {error.GetType().Name}: {error.Message}", cancellationToken);
                _logger.LogError(error, "Mensaje {Posicion} enviado a la DLQ tras {Intentos} intentos fallidos", mensaje.TopicPartitionOffset, intentos);
                _reintentos.Olvidar(mensaje.TopicPartitionOffset);
                return AccionTrasProcesar.Confirmar;
            }
            catch (Exception dlqError) when (dlqError is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Sin DLQ no se puede soltar el mensaje: se sigue reintentando para no perderlo.
                _logger.LogCritical(dlqError, "No se pudo enviar {Posicion} a la DLQ; se seguirá reintentando", mensaje.TopicPartitionOffset);
                return AccionTrasProcesar.Reintentar;
            }
        }
    }
}
