using Confluent.Kafka;
using Infrastructure.Kafka;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Inventory.Tests.Kafka
{
    [TestClass]
    public class ManejadorMensajesTests
    {
        private Mock<IDlqPublisher> _dlq = null!;
        private PoliticaReintentos _reintentos = null!;
        private Func<string, string, Task<ResultadoMovimiento>> _procesar = null!;

        [TestInitialize]
        public void Inicializar()
        {
            _dlq = new Mock<IDlqPublisher>();
            _reintentos = new PoliticaReintentos(3);
            _procesar = (_, _) => Task.FromResult(ResultadoMovimiento.Registrado);
        }

        private ManejadorMensajes Crear() =>
            new(_procesar, _dlq.Object, _reintentos, NullLogger.Instance);

        private static ConsumeResult<string, string> Mensaje(long offset = 10) => new()
        {
            TopicPartitionOffset = new TopicPartitionOffset(KafkaTopics.MovimientosStock, new Partition(0), new Offset(offset)),
            Message = new Message<string, string> { Key = "5", Value = "{}" }
        };

        [DataTestMethod]
        [DataRow(ResultadoMovimiento.Registrado)]
        [DataRow(ResultadoMovimiento.Duplicado)]
        public async Task Manejar_MensajeAplicadoORepetido_HaceCommitSinDlq(ResultadoMovimiento resultado)
        {
            _procesar = (_, _) => Task.FromResult(resultado);

            var accion = await Crear().ManejarAsync(Mensaje(), CancellationToken.None);

            Assert.AreEqual(AccionTrasProcesar.Confirmar, accion);
            _dlq.VerifyNoOtherCalls();
        }

        [TestMethod]
        public async Task Manejar_MensajeDescartado_VaALaDlqYHaceCommit()
        {
            _procesar = (_, _) => Task.FromResult(ResultadoMovimiento.Descartado);
            var mensaje = Mensaje();

            var accion = await Crear().ManejarAsync(mensaje, CancellationToken.None);

            Assert.AreEqual(AccionTrasProcesar.Confirmar, accion);
            _dlq.Verify(d => d.PublicarAsync(mensaje, ManejadorMensajes.MotivoDescartado, It.IsAny<CancellationToken>()), Times.Once);
        }

        [TestMethod]
        public async Task Manejar_ErrorTecnico_ReintentaHastaElMaximoYLuegoVaALaDlq()
        {
            _procesar = (_, _) => throw new TimeoutException("SQL Server no responde");
            var manejador = Crear();
            var mensaje = Mensaje();

            Assert.AreEqual(AccionTrasProcesar.Reintentar, await manejador.ManejarAsync(mensaje, CancellationToken.None));
            Assert.AreEqual(AccionTrasProcesar.Reintentar, await manejador.ManejarAsync(mensaje, CancellationToken.None));
            _dlq.VerifyNoOtherCalls();

            var tercera = await manejador.ManejarAsync(mensaje, CancellationToken.None);

            Assert.AreEqual(AccionTrasProcesar.Confirmar, tercera);
            _dlq.Verify(d => d.PublicarAsync(mensaje, It.Is<string>(m => m.Contains("3 intentos") && m.Contains("TimeoutException")),
                It.IsAny<CancellationToken>()), Times.Once);
            Assert.AreEqual(0, _reintentos.Pendientes);
        }

        [TestMethod]
        public async Task Manejar_ErrorTecnicoQueSeRecupera_NoVaALaDlqYOlvidaLosFallos()
        {
            var llamadas = 0;
            _procesar = (_, _) => ++llamadas == 1
                ? throw new TimeoutException()
                : Task.FromResult(ResultadoMovimiento.Registrado);
            var manejador = Crear();

            Assert.AreEqual(AccionTrasProcesar.Reintentar, await manejador.ManejarAsync(Mensaje(), CancellationToken.None));
            Assert.AreEqual(AccionTrasProcesar.Confirmar, await manejador.ManejarAsync(Mensaje(), CancellationToken.None));

            _dlq.VerifyNoOtherCalls();
            Assert.AreEqual(0, _reintentos.Pendientes);
        }

        [TestMethod]
        public async Task Manejar_SiLaDlqTambienFalla_SigueReintentandoParaNoPerderElMensaje()
        {
            _reintentos = new PoliticaReintentos(1);
            _procesar = (_, _) => throw new TimeoutException();
            _dlq.Setup(d => d.PublicarAsync(It.IsAny<ConsumeResult<string, string>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new KafkaException(ErrorCode.Local_Transport));

            var accion = await Crear().ManejarAsync(Mensaje(), CancellationToken.None);

            Assert.AreEqual(AccionTrasProcesar.Reintentar, accion);
        }

        [TestMethod]
        public void PoliticaReintentos_CuentaCadaMensajePorSeparado()
        {
            var politica = new PoliticaReintentos(2);
            var a = Mensaje(1).TopicPartitionOffset;
            var b = Mensaje(2).TopicPartitionOffset;

            politica.RegistrarFallo(a);
            politica.RegistrarFallo(b);
            politica.RegistrarFallo(a);

            Assert.IsTrue(politica.Agotado(a));
            Assert.IsFalse(politica.Agotado(b));
        }
    }
}
