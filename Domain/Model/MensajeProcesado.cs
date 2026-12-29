namespace Domain.Model;

public class MensajeProcesado
{
    public Guid IdEvento { get; set; }
    public string Topic { get; set; } = string.Empty;
    public DateTime FechaProcesado { get; set; }
}
