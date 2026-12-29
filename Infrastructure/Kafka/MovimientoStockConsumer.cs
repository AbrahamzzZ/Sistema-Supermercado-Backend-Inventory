using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog.Context;
using System.Text;

namespace Infrastructure.Kafka
{
    public class MovimientoStockConsumer : BackgroundService
    {
        public const string CorrelationHeader = "X-Correlation-Id";
        public static readonly string[] Topics = { KafkaTopics.MovimientosStock, KafkaTopics.ReservasStock };

        private static readonly TimeSpan EsperaReintento = TimeSpan.FromSeconds(5);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<MovimientoStockConsumer> _logger;
        private readonly ConsumerConfig _config;
        private readonly ManejadorMensajes _manejador;

        public MovimientoStockConsumer(IServiceScopeFactory scopeFactory, IDlqPublisher dlq, IConfiguration configuration,
            ILogger<MovimientoStockConsumer> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _config = new ConsumerConfig
            {
                BootstrapServers = configuration["Kafka:BootstrapServers"] ?? "localhost:9092",
                GroupId = configuration["Kafka:GroupId"] ?? "inventory-service",
                AutoOffsetReset = AutoOffsetReset.Earliest,
                EnableAutoCommit = false
            };
            var reintentos = new PoliticaReintentos(configuration.GetValue("Kafka:MaxIntentos", PoliticaReintentos.MaxIntentosPorDefecto));
            _manejador = new ManejadorMensajes(ProcesarAsync, dlq, reintentos, logger);
        }

        protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
            Task.Factory.StartNew(() => ConsumirAsync(stoppingToken), stoppingToken, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

        private async Task ConsumirAsync(CancellationToken stoppingToken)
        {
            using var consumer = new ConsumerBuilder<string, string>(_config)
                .SetErrorHandler((_, e) => _logger.LogWarning("Kafka: {Reason}", e.Reason))
                .Build();

            consumer.Subscribe(Topics);
            _logger.LogInformation("Consumidor Kafka suscrito a {Topics}", string.Join(", ", Topics));

            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    ConsumeResult<string, string> result;
                    try
                    {
                        result = consumer.Consume(stoppingToken);
                    }
                    catch (ConsumeException ex)
                    {
                        _logger.LogWarning(ex, "Error consumiendo de Kafka, reintentando en 5s");
                        await Task.Delay(EsperaReintento, stoppingToken);
                        continue;
                    }

                    var correlationId = LeerHeader(result.Message.Headers, CorrelationHeader) ?? Guid.NewGuid().ToString("N");

                    using (LogContext.PushProperty("CorrelationId", correlationId))
                    using (LogContext.PushProperty("RequestPath", $"kafka/{result.Topic}"))
                    using (LogContext.PushProperty("RequestMethod", "CONSUME"))
                    {
                        var accion = await _manejador.ManejarAsync(result, stoppingToken);
                        if (accion == AccionTrasProcesar.Confirmar)
                        {
                            consumer.Commit(result);
                        }
                        else
                        {
                            consumer.Seek(result.TopicPartitionOffset);
                            await Task.Delay(EsperaReintento, stoppingToken);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                consumer.Close();
            }
        }

        private async Task<ResultadoMovimiento> ProcesarAsync(string topic, string json)
        {
            using var scope = _scopeFactory.CreateScope();
            var processor = scope.ServiceProvider.GetRequiredService<MovimientoStockProcessor>();
            return await processor.ProcesarAsync(topic, json);
        }

        private static string? LeerHeader(Headers? headers, string nombre)
        {
            if (headers is not null && headers.TryGetLastBytes(nombre, out var bytes) && bytes is { Length: > 0 })
                return Encoding.UTF8.GetString(bytes);
            return null;
        }
    }
}
