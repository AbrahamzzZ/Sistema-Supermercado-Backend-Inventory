namespace Domain.Model;

public class ReservaStockDetalle
{
    public Guid IdReserva { get; set; }
    public int IdProducto { get; set; }
    public int Cantidad { get; set; }
}
