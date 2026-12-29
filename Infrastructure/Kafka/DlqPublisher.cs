using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Text;

namespace Infrastructure.Kafka
{
    public interface IDlqPublisher
    {
        /// <summary>Copia el mensaje original en "&lt;topic&gt;.dlq" con el motivo en las cabeceras.</summary>
        Task PublicarAsync(ConsumeResult<string, string> original, string motivo, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Dead Letter Queue: los mensajes que no se pueden aplicar no se pierden ni bloquean el consumo,
    /// quedan en otro topic para revisarlos y, si se corrige el problema, volver a publicarlos.
    /// </summary>
    public sealed class KafkaDlqPublisher : IDlqPublisher, IDisposable
    {
        public const string HeaderMotivo = "x-dlq-motivo";
        public const string HeaderOrigen = "x-dlq-origen";
        public const string HeaderFecha = "x-dlq-fecha";

        private readonly IProducer<string, string> _producer;
        private readonly ILogger<KafkaDlqPublisher> _logger;

        public KafkaDlqPublisher(IConfiguration configuration, ILogger<KafkaDlqPublisher> logger)
        {
            _logger = logger;
            _producer = new ProducerBuilder<string, string>(new ProducerConfig
            {
                BootstrapServers = configuration["Kafka:BootstrapServers"] ?? "localhost:9092",
                Acks = Acks.All,
                EnableIdempotence = true,
                MessageTimeoutMs = 10000
            }).Build();
        }

        public async Task PublicarAsync(ConsumeResult<string, string> original, string motivo, CancellationToken cancellationToken)
        {
            var headers = new Headers();
            if (original.Message.Headers is not null)
                foreach (var header in original.Message.Headers)
                    headers.Add(header.Key, header.GetValueBytes());

            headers.Add(HeaderMotivo, Encoding.UTF8.GetBytes(Recortar(motivo, 1000)));
            headers.Add(HeaderOrigen, Encoding.UTF8.GetBytes(original.TopicPartitionOffset.ToString()));
            headers.Add(HeaderFecha, Encoding.UTF8.GetBytes(DateTime.UtcNow.ToString("O")));

            var destino = KafkaTopics.Dlq(original.Topic);
            await _producer.ProduceAsync(destino, new Message<string, string>
            {
                Key = original.Message.Key,
                Value = original.Message.Value,
                Headers = headers
            }, cancellationToken);

            _logger.LogWarning("Mensaje {Origen} enviado a {Dlq}: {Motivo}", original.TopicPartitionOffset, destino, motivo);
        }

        private static string Recortar(string texto, int maximo) => texto.Length <= maximo ? texto : texto[..maximo];

        public void Dispose()
        {
            _producer.Flush(TimeSpan.FromSeconds(5));
            _producer.Dispose();
        }
    }
}
