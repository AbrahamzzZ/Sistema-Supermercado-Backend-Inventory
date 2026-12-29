using Confluent.Kafka;

namespace Infrastructure.Kafka
{
    /// <summary>
    /// Cuenta los fallos técnicos de cada mensaje (por topic, partición y offset).
    /// Cuando un mensaje llega al máximo deja de reintentarse y se manda a la DLQ,
    /// así un mensaje "envenenado" no bloquea la partición para siempre.
    /// </summary>
    public sealed class PoliticaReintentos
    {
        public const int MaxIntentosPorDefecto = 5;

        private readonly Dictionary<TopicPartitionOffset, int> _fallos = new();

        public PoliticaReintentos(int maxIntentos)
        {
            MaxIntentos = maxIntentos > 0 ? maxIntentos : MaxIntentosPorDefecto;
        }

        public int MaxIntentos { get; }

        /// <summary>Anota un fallo y devuelve cuántos lleva el mensaje.</summary>
        public int RegistrarFallo(TopicPartitionOffset mensaje)
        {
            _fallos.TryGetValue(mensaje, out var intentos);
            _fallos[mensaje] = ++intentos;
            return intentos;
        }

        public bool Agotado(TopicPartitionOffset mensaje) =>
            _fallos.TryGetValue(mensaje, out var intentos) && intentos >= MaxIntentos;

        /// <summary>El mensaje ya se resolvió (aplicado o enviado a la DLQ).</summary>
        public void Olvidar(TopicPartitionOffset mensaje) => _fallos.Remove(mensaje);

        public int Pendientes => _fallos.Count;
    }
}
