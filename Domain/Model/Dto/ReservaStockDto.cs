namespace Domain.Model.Dto
{
    public class SolicitudReservaStock
    {
        public Guid IdReserva { get; set; }
        public string Referencia { get; set; } = "VENTA";
        public List<ItemReservaStock> Items { get; set; } = new();
    }

    public class ItemReservaStock
    {
        public int IdProducto { get; set; }
        public int Cantidad { get; set; }
    }

    public class ReservaStockCreada
    {
        public Guid IdReserva { get; set; }
        public List<PrecioReservado> Items { get; set; } = new();
    }

    public class PrecioReservado
    {
        public int IdProducto { get; set; }
        public int Cantidad { get; set; }
        public decimal? PrecioVenta { get; set; }
    }

    public class ConfirmacionReservaStock
    {
        public Guid IdEvento { get; set; }
        public Guid IdReserva { get; set; }
        public int? IdUsuario { get; set; }
    }

    public class ResultadoConfirmacionReserva
    {
        public bool Duplicado { get; set; }
        public string? EstadoAnterior { get; set; }
    }
}
