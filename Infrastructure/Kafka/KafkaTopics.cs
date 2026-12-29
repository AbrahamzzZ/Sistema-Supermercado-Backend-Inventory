namespace Infrastructure.Kafka
{
    public static class KafkaTopics
    {
        public const string MovimientosStock = "movimientos-stock";
        public const string ReservasStock = "reservas-stock";
        public static string Dlq(string topic) => topic + ".dlq";
    }
}
