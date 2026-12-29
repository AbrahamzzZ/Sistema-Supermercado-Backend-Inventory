using Infrastructure.Repository.InterfacesRepository;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Services
{
    /// <summary>
    /// Devuelve al inventario el stock de las reservas que vencieron sin confirmarse
    /// (Order se cayó, la venta falló y no alcanzó a liberarla, etc.).
    /// </summary>
    public class LiberadorReservasVencidas : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<LiberadorReservasVencidas> _logger;
        private readonly TimeSpan _intervalo;

        public LiberadorReservasVencidas(IServiceScopeFactory scopeFactory, IConfiguration configuration, ILogger<LiberadorReservasVencidas> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            var segundos = configuration.GetValue("Reservas:IntervaloLiberacionSegundos", 60);
            _intervalo = TimeSpan.FromSeconds(segundos > 0 ? segundos : 60);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(_intervalo);
            do
            {
                try
                {
                    await LiberarVencidasAsync();
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "No se pudieron liberar las reservas vencidas; se reintenta en {Intervalo}", _intervalo);
                }
            }
            while (await EsperarAsync(timer, stoppingToken));
        }

        public async Task<int> LiberarVencidasAsync()
        {
            using var scope = _scopeFactory.CreateScope();
            var repositorio = scope.ServiceProvider.GetRequiredService<IReservaStockRepository>();

            var total = 0;
            int lote;
            // Por lotes para no bloquear muchas filas a la vez.
            do
            {
                lote = await repositorio.LiberarAsync(null);
                total += lote;
            }
            while (lote >= 100);

            if (total > 0)
                _logger.LogWarning("Se liberaron {Total} reservas de stock vencidas", total);
            return total;
        }

        private static async Task<bool> EsperarAsync(PeriodicTimer timer, CancellationToken stoppingToken)
        {
            try
            {
                return await timer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }
}
