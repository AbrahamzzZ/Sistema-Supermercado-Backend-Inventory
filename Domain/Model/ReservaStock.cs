namespace Domain.Model;

public class ReservaStock
{
    public const string Pendiente = "PENDIENTE";
    public const string Confirmada = "CONFIRMADA";
    public const string Liberada = "LIBERADA";

    public Guid IdReserva { get; set; }
    public string Referencia { get; set; } = string.Empty;
    public string Estado { get; set; } = Pendiente;
    public int? IdUsuario { get; set; }
    public DateTime FechaCreacion { get; set; }
    public DateTime FechaExpira { get; set; }
    public DateTime? FechaCierre { get; set; }

    public virtual ICollection<ReservaStockDetalle> Detalles { get; set; } = new List<ReservaStockDetalle>();
}
