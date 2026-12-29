using Domain.Model.Dto;
using Infrastructure.Kafka;
using Infrastructure.Repository.InterfacesRepository;
using Infrastructure.Services.Validators;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Inventory.Tests.Kafka
{
    [TestClass]
    public class MovimientoStockProcessorTests
    {
        private Mock<IProductoStockRepository> _repositorio = null!;
        private Mock<IReservaStockRepository> _reservas = null!;
        private MovimientoStockProcessor _processor = null!;

        [TestInitialize]
        public void Inicializar()
        {
            _repositorio = new Mock<IProductoStockRepository>();
            _repositorio.Setup(r => r.RegistrarMovimientoAsync(It.IsAny<ProductoMovimientoStock>(), It.IsAny<int?>())).ReturnsAsync(1);
            _reservas = new Mock<IReservaStockRepository>();
            _reservas.Setup(r => r.ConfirmarAsync(It.IsAny<ConfirmacionReservaStock>(), It.IsAny<string>()))
                     .ReturnsAsync(new ResultadoConfirmacionReserva { EstadoAnterior = "PENDIENTE" });
            _processor = new MovimientoStockProcessor(new ProductoStockValidator(), _repositorio.Object, _reservas.Object, NullLogger<MovimientoStockProcessor>.Instance);
        }

        [TestMethod]
        public async Task Procesar_MensajeDeVenta_RegistraLaSalidaConElUsuarioDelMensaje()
        {
            const string json = """{"IdProducto":5,"Tipo":"SALIDA","Cantidad":3,"PrecioCompra":null,"PrecioVenta":2.5,"Referencia":"VENTA","IdUsuario":7}""";

            var resultado = await _processor.ProcesarAsync(json);

            Assert.AreEqual(ResultadoMovimiento.Registrado, resultado);
            _repositorio.Verify(r => r.RegistrarMovimientoAsync(
                It.Is<ProductoMovimientoStock>(m => m.IdProducto == 5 && m.Tipo == "SALIDA" && m.Cantidad == 3 && m.PrecioVenta == 2.5m),
                7), Times.Once);
        }

        [TestMethod]
        public async Task Procesar_JsonInvalido_SeDescartaSinTocarLaBase()
        {
            var resultado = await _processor.ProcesarAsync("esto no es json");

            Assert.AreEqual(ResultadoMovimiento.Descartado, resultado);
            _repositorio.Verify(r => r.RegistrarMovimientoAsync(It.IsAny<ProductoMovimientoStock>(), It.IsAny<int?>()), Times.Never);
        }

        [DataTestMethod]
        [DataRow("""{"idProducto":5,"tipo":"DEVOLUCION","cantidad":1,"referencia":"VENTA"}""", DisplayName = "Tipo desconocido")]
        [DataRow("""{"idProducto":5,"tipo":"ENTRADA","cantidad":0,"referencia":"COMPRA"}""", DisplayName = "Cantidad cero")]
        [DataRow("""{"idProducto":0,"tipo":"ENTRADA","cantidad":2,"referencia":"COMPRA"}""", DisplayName = "Producto inválido")]
        public async Task Procesar_MovimientoInvalido_SeDescartaSinTocarLaBase(string json)
        {
            var resultado = await _processor.ProcesarAsync(json);

            Assert.AreEqual(ResultadoMovimiento.Descartado, resultado);
            _repositorio.Verify(r => r.RegistrarMovimientoAsync(It.IsAny<ProductoMovimientoStock>(), It.IsAny<int?>()), Times.Never);
        }

        [TestMethod]
        public async Task Procesar_ErrorTecnicoDeLaBase_SePropagaParaQueElConsumidorReintente()
        {
            _repositorio.Setup(r => r.RegistrarMovimientoAsync(It.IsAny<ProductoMovimientoStock>(), It.IsAny<int?>()))
                        .ThrowsAsync(new TimeoutException("SQL Server no responde"));
            const string json = """{"idProducto":5,"tipo":"ENTRADA","cantidad":2,"referencia":"COMPRA"}""";

            await Assert.ThrowsExceptionAsync<TimeoutException>(() => _processor.ProcesarAsync(json));
        }

        [TestMethod]
        public async Task Procesar_EventoRepetido_DevuelveDuplicado()
        {
            _repositorio.Setup(r => r.RegistrarMovimientoAsync(It.IsAny<ProductoMovimientoStock>(), It.IsAny<int?>())).ReturnsAsync(0);
            const string json = """{"idEvento":"0b9a8c1e-0000-4000-8000-000000000001","idProducto":5,"tipo":"ENTRADA","cantidad":2,"referencia":"COMPRA"}""";

            var resultado = await _processor.ProcesarAsync(json);

            Assert.AreEqual(ResultadoMovimiento.Duplicado, resultado);
            _repositorio.Verify(r => r.RegistrarMovimientoAsync(
                It.Is<ProductoMovimientoStock>(m => m.IdEvento == Guid.Parse("0b9a8c1e-0000-4000-8000-000000000001")), null), Times.Once);
        }

        [TestMethod]
        public async Task ProcesarPorTopic_MovimientosStock_RegistraElMovimiento()
        {
            const string json = """{"idProducto":5,"tipo":"ENTRADA","cantidad":2,"referencia":"COMPRA"}""";

            var resultado = await _processor.ProcesarAsync(KafkaTopics.MovimientosStock, json);

            Assert.AreEqual(ResultadoMovimiento.Registrado, resultado);
            _reservas.VerifyNoOtherCalls();
        }

        [TestMethod]
        public async Task ProcesarPorTopic_ReservasStock_ConfirmaLaReserva()
        {
            const string json = """{"idEvento":"0b9a8c1e-0000-4000-8000-000000000002","idReserva":"0b9a8c1e-0000-4000-8000-000000000003","idUsuario":7}""";

            var resultado = await _processor.ProcesarAsync(KafkaTopics.ReservasStock, json);

            Assert.AreEqual(ResultadoMovimiento.Registrado, resultado);
            _reservas.Verify(r => r.ConfirmarAsync(
                It.Is<ConfirmacionReservaStock>(c => c.IdReserva == Guid.Parse("0b9a8c1e-0000-4000-8000-000000000003") && c.IdUsuario == 7),
                KafkaTopics.ReservasStock), Times.Once);
            _repositorio.Verify(r => r.RegistrarMovimientoAsync(It.IsAny<ProductoMovimientoStock>(), It.IsAny<int?>()), Times.Never);
        }

        [TestMethod]
        public async Task ProcesarPorTopic_ConfirmacionRepetida_DevuelveDuplicado()
        {
            _reservas.Setup(r => r.ConfirmarAsync(It.IsAny<ConfirmacionReservaStock>(), It.IsAny<string>()))
                     .ReturnsAsync(new ResultadoConfirmacionReserva { Duplicado = true });
            const string json = """{"idEvento":"0b9a8c1e-0000-4000-8000-000000000002","idReserva":"0b9a8c1e-0000-4000-8000-000000000003"}""";

            var resultado = await _processor.ProcesarAsync(KafkaTopics.ReservasStock, json);

            Assert.AreEqual(ResultadoMovimiento.Duplicado, resultado);
        }

        [DataTestMethod]
        [DataRow("""{"idReserva":"0b9a8c1e-0000-4000-8000-000000000003"}""", DisplayName = "Sin IdEvento")]
        [DataRow("""{"idEvento":"0b9a8c1e-0000-4000-8000-000000000002"}""", DisplayName = "Sin IdReserva")]
        [DataRow("no es json", DisplayName = "JSON inválido")]
        public async Task ProcesarPorTopic_ConfirmacionInvalida_SeDescarta(string json)
        {
            var resultado = await _processor.ProcesarAsync(KafkaTopics.ReservasStock, json);

            Assert.AreEqual(ResultadoMovimiento.Descartado, resultado);
            _reservas.Verify(r => r.ConfirmarAsync(It.IsAny<ConfirmacionReservaStock>(), It.IsAny<string>()), Times.Never);
        }

        [TestMethod]
        public async Task ProcesarPorTopic_TopicDesconocido_SeDescarta()
        {
            var resultado = await _processor.ProcesarAsync("otro-topic", "{}");

            Assert.AreEqual(ResultadoMovimiento.Descartado, resultado);
        }
    }
}
