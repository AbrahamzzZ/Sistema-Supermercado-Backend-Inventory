using Domain.Model.Dto;
using Infrastructure.Repository.InterfacesRepository;
using Infrastructure.Security;
using Infrastructure.Services;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System.Reflection;

namespace Inventory.Tests.Services
{
    [TestClass]
    public class ReservaStockServiceTests
    {
        private Mock<IReservaStockRepository> _repositorio = null!;
        private Mock<ICurrentUserService> _usuario = null!;

        [TestInitialize]
        public void Inicializar()
        {
            _repositorio = new Mock<IReservaStockRepository>();
            _repositorio.Setup(r => r.ObtenerPreciosVentaAsync(It.IsAny<IReadOnlyCollection<int>>()))
                        .ReturnsAsync(new Dictionary<int, decimal?>());
            _usuario = new Mock<ICurrentUserService>();
            _usuario.Setup(u => u.IdUsuario).Returns(7);
        }

        private ReservaStockService Crear(Dictionary<string, string?>? config = null) =>
            new(_repositorio.Object, _usuario.Object,
                new ConfigurationBuilder().AddInMemoryCollection(config ?? new()).Build(),
                NullLogger<ReservaStockService>.Instance);

        private static SolicitudReservaStock Solicitud() => new()
        {
            IdReserva = Guid.NewGuid(),
            Items = { new ItemReservaStock { IdProducto = 5, Cantidad = 2 }, new ItemReservaStock { IdProducto = 6, Cantidad = 1 } }
        };

        [TestMethod]
        public async Task Reservar_SolicitudValida_ReservaConElUsuarioYLosMinutosConfigurados()
        {
            var solicitud = Solicitud();

            var respuesta = await Crear(new() { ["Reservas:MinutosExpiracion"] = "15" }).ReservarAsync(solicitud);

            Assert.IsTrue(respuesta.IsSuccess);
            _repositorio.Verify(r => r.ReservarAsync(solicitud, 7, 15), Times.Once);
        }

        [TestMethod]
        public async Task Reservar_DevuelveElPrecioDeVentaDeCadaProductoAgrupado()
        {
            _repositorio.Setup(r => r.ObtenerPreciosVentaAsync(It.IsAny<IReadOnlyCollection<int>>()))
                        .ReturnsAsync(new Dictionary<int, decimal?> { [5] = 2.50m });
            var solicitud = Solicitud();
            solicitud.Items.Add(new ItemReservaStock { IdProducto = 5, Cantidad = 3 });

            var respuesta = await Crear().ReservarAsync(solicitud);

            var data = (ReservaStockCreada)respuesta.Data!;
            Assert.AreEqual(solicitud.IdReserva, data.IdReserva);
            Assert.AreEqual(5, data.Items.Single(i => i.IdProducto == 5).Cantidad);
            Assert.AreEqual(2.50m, data.Items.Single(i => i.IdProducto == 5).PrecioVenta);
            Assert.IsNull(data.Items.Single(i => i.IdProducto == 6).PrecioVenta);
        }

        [TestMethod]
        public async Task Reservar_SinConfiguracion_UsaDiezMinutos()
        {
            await Crear().ReservarAsync(Solicitud());

            _repositorio.Verify(r => r.ReservarAsync(It.IsAny<SolicitudReservaStock>(), 7, ReservaStockService.MinutosExpiracionPorDefecto), Times.Once);
        }

        [TestMethod]
        public async Task Reservar_SolicitudInvalida_NoLlegaALaBase()
        {
            var sinId = Solicitud(); sinId.IdReserva = Guid.Empty;
            var sinItems = Solicitud(); sinItems.Items.Clear();
            var cantidadCero = Solicitud(); cantidadCero.Items[0].Cantidad = 0;
            var productoInvalido = Solicitud(); productoInvalido.Items[0].IdProducto = 0;

            foreach (var solicitud in new[] { null!, sinId, sinItems, cantidadCero, productoInvalido })
                Assert.IsFalse((await Crear().ReservarAsync(solicitud)).IsSuccess);

            _repositorio.VerifyNoOtherCalls();
        }

        [TestMethod]
        public async Task Reservar_StockInsuficiente_DevuelveElMensajeDelProcedimiento()
        {
            const string motivo = "Stock insuficiente: producto 5 (disponible 1, solicitado 2)";
            _repositorio.Setup(r => r.ReservarAsync(It.IsAny<SolicitudReservaStock>(), It.IsAny<int?>(), It.IsAny<int>()))
                        .ThrowsAsync(CrearSqlException(50001, motivo));

            var respuesta = await Crear().ReservarAsync(Solicitud());

            Assert.IsFalse(respuesta.IsSuccess);
            Assert.AreEqual(motivo, respuesta.Message);
        }

        [TestMethod]
        public async Task Liberar_ReservaPendiente_DevuelveElStock()
        {
            var id = Guid.NewGuid();
            _repositorio.Setup(r => r.LiberarAsync(id, It.IsAny<int>())).ReturnsAsync(1);

            var respuesta = await Crear().LiberarAsync(id);

            Assert.IsTrue(respuesta.IsSuccess);
            Assert.AreEqual("Reserva liberada", respuesta.Message);
        }

        [TestMethod]
        public async Task Liberar_ReservaYaCerrada_EsIdempotente()
        {
            var respuesta = await Crear().LiberarAsync(Guid.NewGuid());

            Assert.IsTrue(respuesta.IsSuccess);
            Assert.AreEqual("La reserva no estaba pendiente", respuesta.Message);
        }

        /// <summary>SqlException no tiene constructor público: se arma por reflexión como hace SqlClient.</summary>
        private static SqlException CrearSqlException(int numero, string mensaje)
        {
            var coleccion = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
            var ctorError = typeof(SqlError).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance)
                .OrderByDescending(c => c.GetParameters().Length).First();
            var argumentos = ctorError.GetParameters().Select(p => p.Name switch
            {
                "infoNumber" => (object?)numero,
                "errorState" => (byte)1,
                "errorClass" => (byte)16,
                "server" => "test",
                "errorMessage" => mensaje,
                "procedure" => "PA_RESERVAR_STOCK",
                "lineNumber" => 1,
                "win32ErrorCode" => 0u,
                _ => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null
            }).ToArray();
            var error = (SqlError)ctorError.Invoke(argumentos);
            typeof(SqlErrorCollection).GetMethod("Add", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(coleccion, new object[] { error });

            return (SqlException)typeof(SqlException).GetMethod("CreateException", BindingFlags.NonPublic | BindingFlags.Static,
                null, new[] { typeof(SqlErrorCollection), typeof(string) }, null)!.Invoke(null, new object[] { coleccion, "11.0.0" })!;
        }
    }
}
