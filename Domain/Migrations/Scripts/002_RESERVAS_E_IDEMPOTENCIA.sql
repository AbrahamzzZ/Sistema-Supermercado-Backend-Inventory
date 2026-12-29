-- =====================================================================
-- 002 - Reservas de stock y consumidor idempotente
--
-- Reservas: Order aparta el stock ANTES de guardar la venta (PA_RESERVAR_STOCK).
-- El stock se descuenta al reservar, así dos cajeros no pueden vender la misma unidad.
-- Después Order confirma la reserva por Kafka (PA_CONFIRMAR_RESERVA) o la libera si
-- no pudo guardar la venta (PA_LIBERAR_RESERVA). Si nadie la confirma, vence y se
-- devuelve el stock (PA_LIBERAR_RESERVAS_VENCIDAS).
--
-- Idempotencia: cada evento de Kafka trae un ID_EVENTO. Se guarda en MENSAJE_PROCESADO
-- en la misma transacción que aplica el cambio; si el evento llega repetido, no se aplica.
--
-- Errores de NEGOCIO (no se reintentan; el consumidor los envía a la DLQ):
--   50001 -> Stock insuficiente.
--   50002 -> Tipo de movimiento inválido.
--   50003 -> Reserva sin productos o con cantidades inválidas.
--   50004 -> La reserva no existe.
-- =====================================================================

-- ---------------------------------------------------------------------
-- Movimiento de stock (ENTRADA de compras, ajustes) ahora idempotente
-- ---------------------------------------------------------------------
CREATE OR ALTER PROCEDURE PA_REGISTRAR_MOVIMIENTO_STOCK
(
    @ID_PRODUCTO   INT,
    @TIPO          VARCHAR(20),          -- 'ENTRADA' | 'SALIDA'
    @CANTIDAD      INT,
    @PRECIO_COMPRA DECIMAL(10,2) = NULL,
    @PRECIO_VENTA  DECIMAL(10,2) = NULL,
    @REFERENCIA    VARCHAR(50),          -- 'COMPRA' | 'VENTA' | 'AJUSTE' ...
    @ID_USUARIO    INT = NULL,           -- usuario que originó el movimiento (auditoría)
    @ID_EVENTO     UNIQUEIDENTIFIER = NULL, -- evento de Kafka; NULL si llega por HTTP
    @TOPIC         VARCHAR(100) = NULL,
    @DUPLICADO     BIT = 0 OUTPUT        -- 1 si el evento ya se había aplicado
)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET @DUPLICADO = 0;

    BEGIN TRY
        IF @TIPO NOT IN ('ENTRADA', 'SALIDA')
            THROW 50002, 'Tipo de movimiento inválido. Debe ser ENTRADA o SALIDA.', 1;

        BEGIN TRANSACTION;

        IF @ID_EVENTO IS NOT NULL
        BEGIN
            IF EXISTS (SELECT 1 FROM MENSAJE_PROCESADO WITH (UPDLOCK, HOLDLOCK) WHERE ID_EVENTO = @ID_EVENTO)
            BEGIN
                SET @DUPLICADO = 1;
                COMMIT TRANSACTION;
                RETURN;
            END

            INSERT INTO MENSAJE_PROCESADO (ID_EVENTO, TOPIC) VALUES (@ID_EVENTO, ISNULL(@TOPIC, ''));
        END

        DECLARE @STOCK_ACTUAL INT,
                @PRECIO_COMPRA_ANTERIOR DECIMAL(10,2),
                @PRECIO_VENTA_ANTERIOR  DECIMAL(10,2);

        -- UPDLOCK/HOLDLOCK: evita que dos movimientos simultáneos del mismo producto lean el mismo stock
        SELECT @STOCK_ACTUAL = STOCK,
               @PRECIO_COMPRA_ANTERIOR = PRECIO_COMPRA,
               @PRECIO_VENTA_ANTERIOR  = PRECIO_VENTA
        FROM PRODUCTO_STOCK WITH (UPDLOCK, HOLDLOCK)
        WHERE ID_PRODUCTO = @ID_PRODUCTO;

        -- 1. Crear registro de stock si no existe
        IF @STOCK_ACTUAL IS NULL
        BEGIN
            INSERT INTO PRODUCTO_STOCK (ID_PRODUCTO, STOCK, PRECIO_COMPRA, PRECIO_VENTA, ID_USUARIO_CREACION)
            VALUES (@ID_PRODUCTO, 0, NULL, NULL, @ID_USUARIO);

            SET @STOCK_ACTUAL = 0;
        END

        -- 2. Validar stock solo si es SALIDA
        IF @TIPO = 'SALIDA' AND @STOCK_ACTUAL < @CANTIDAD
            THROW 50001, 'Stock insuficiente para el producto.', 1;

        -- 3. Calcular precios nuevos (solo una ENTRADA puede cambiar precios)
        DECLARE @PRECIO_COMPRA_NUEVO DECIMAL(10,2) =
                    CASE WHEN @TIPO = 'ENTRADA' AND @PRECIO_COMPRA IS NOT NULL THEN @PRECIO_COMPRA ELSE @PRECIO_COMPRA_ANTERIOR END,
                @PRECIO_VENTA_NUEVO DECIMAL(10,2) =
                    CASE WHEN @TIPO = 'ENTRADA' AND @PRECIO_VENTA IS NOT NULL THEN @PRECIO_VENTA ELSE @PRECIO_VENTA_ANTERIOR END;

        -- 4. Actualizar stock, precios y auditoría
        UPDATE PRODUCTO_STOCK
        SET STOCK = CASE WHEN @TIPO = 'ENTRADA' THEN STOCK + @CANTIDAD ELSE STOCK - @CANTIDAD END,
            PRECIO_COMPRA = @PRECIO_COMPRA_NUEVO,
            PRECIO_VENTA  = @PRECIO_VENTA_NUEVO,
            ID_USUARIO_MODIFICACION = @ID_USUARIO,
            FECHA_MODIFICACION      = SYSUTCDATETIME()
        WHERE ID_PRODUCTO = @ID_PRODUCTO;

        -- 5. Historial de precios: solo si cambió algún precio (incluye la primera vez que tiene precio)
        IF @TIPO = 'ENTRADA'
           AND (   (@PRECIO_COMPRA_NUEVO IS NOT NULL AND (@PRECIO_COMPRA_ANTERIOR IS NULL OR @PRECIO_COMPRA_NUEVO <> @PRECIO_COMPRA_ANTERIOR))
                OR (@PRECIO_VENTA_NUEVO  IS NOT NULL AND (@PRECIO_VENTA_ANTERIOR  IS NULL OR @PRECIO_VENTA_NUEVO  <> @PRECIO_VENTA_ANTERIOR)))
        BEGIN
            INSERT INTO HISTORIAL_PRECIO
                (ID_PRODUCTO, PRECIO_COMPRA_ANTERIOR, PRECIO_COMPRA_NUEVO, PRECIO_VENTA_ANTERIOR, PRECIO_VENTA_NUEVO, REFERENCIA, ID_USUARIO_CREACION)
            VALUES
                (@ID_PRODUCTO, @PRECIO_COMPRA_ANTERIOR, @PRECIO_COMPRA_NUEVO, @PRECIO_VENTA_ANTERIOR, @PRECIO_VENTA_NUEVO, @REFERENCIA, @ID_USUARIO);
        END

        -- 6. Registrar movimiento (inmutable)
        INSERT INTO MOVIMIENTO_STOCK (ID_PRODUCTO, TIPO, CANTIDAD, REFERENCIA, ID_USUARIO_CREACION)
        VALUES (@ID_PRODUCTO, @TIPO, @CANTIDAD, @REFERENCIA, @ID_USUARIO);

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;
        THROW;  -- relanza el error original (conserva el número 50001/50002)
    END CATCH
END;
GO

-- ---------------------------------------------------------------------
-- Reservar: valida y descuenta el stock de todos los productos a la vez
-- @ITEMS: JSON [{"idProducto":1,"cantidad":2}, ...]
-- ---------------------------------------------------------------------
CREATE OR ALTER PROCEDURE PA_RESERVAR_STOCK
(
    @ID_RESERVA UNIQUEIDENTIFIER,
    @REFERENCIA VARCHAR(50),
    @ID_USUARIO INT = NULL,
    @MINUTOS    INT,
    @ITEMS      NVARCHAR(MAX)
)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRY
        DECLARE @DETALLE TABLE (ID_PRODUCTO INT PRIMARY KEY, CANTIDAD INT NOT NULL);

        -- Si el mismo producto viene en varias líneas, se suman
        INSERT INTO @DETALLE (ID_PRODUCTO, CANTIDAD)
        SELECT ID_PRODUCTO, SUM(CANTIDAD)
        FROM OPENJSON(@ITEMS) WITH (ID_PRODUCTO INT '$.idProducto', CANTIDAD INT '$.cantidad')
        GROUP BY ID_PRODUCTO;

        IF NOT EXISTS (SELECT 1 FROM @DETALLE)
           OR EXISTS (SELECT 1 FROM @DETALLE WHERE ID_PRODUCTO IS NULL OR CANTIDAD IS NULL OR CANTIDAD <= 0)
            THROW 50003, 'La reserva debe tener productos con cantidades mayores que 0.', 1;

        BEGIN TRANSACTION;

        -- Idempotente: si Order reintenta con el mismo ID, no se reserva dos veces
        IF EXISTS (SELECT 1 FROM RESERVA_STOCK WITH (UPDLOCK, HOLDLOCK) WHERE ID_RESERVA = @ID_RESERVA)
        BEGIN
            COMMIT TRANSACTION;
            RETURN;
        END

        -- Bloquea las filas de todos los productos antes de leer el stock
        DECLARE @BLOQUEADOS INT;
        SELECT @BLOQUEADOS = COUNT(*)
        FROM PRODUCTO_STOCK WITH (UPDLOCK, HOLDLOCK)
        WHERE ID_PRODUCTO IN (SELECT ID_PRODUCTO FROM @DETALLE);

        DECLARE @FALTANTES NVARCHAR(MAX);
        SELECT @FALTANTES = STRING_AGG(
                   CONCAT(N'producto ', D.ID_PRODUCTO, N' (disponible ', ISNULL(P.STOCK, 0), N', solicitado ', D.CANTIDAD, N')'),
                   N'; ')
        FROM @DETALLE D
        LEFT JOIN PRODUCTO_STOCK P ON P.ID_PRODUCTO = D.ID_PRODUCTO
        WHERE ISNULL(P.STOCK, 0) < D.CANTIDAD;

        IF @FALTANTES IS NOT NULL
        BEGIN
            DECLARE @MENSAJE NVARCHAR(2048) = CONCAT(N'Stock insuficiente: ', @FALTANTES);
            THROW 50001, @MENSAJE, 1;
        END

        UPDATE P
        SET P.STOCK = P.STOCK - D.CANTIDAD,
            P.ID_USUARIO_MODIFICACION = @ID_USUARIO,
            P.FECHA_MODIFICACION = SYSUTCDATETIME()
        FROM PRODUCTO_STOCK P
        INNER JOIN @DETALLE D ON D.ID_PRODUCTO = P.ID_PRODUCTO;

        INSERT INTO RESERVA_STOCK (ID_RESERVA, REFERENCIA, ESTADO, ID_USUARIO, FECHA_EXPIRA)
        VALUES (@ID_RESERVA, @REFERENCIA, 'PENDIENTE', @ID_USUARIO, DATEADD(MINUTE, @MINUTOS, SYSUTCDATETIME()));

        INSERT INTO RESERVA_STOCK_DETALLE (ID_RESERVA, ID_PRODUCTO, CANTIDAD)
        SELECT @ID_RESERVA, ID_PRODUCTO, CANTIDAD FROM @DETALLE;

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END;
GO

-- ---------------------------------------------------------------------
-- Confirmar: la venta quedó guardada en Order (llega por Kafka)
-- ---------------------------------------------------------------------
CREATE OR ALTER PROCEDURE PA_CONFIRMAR_RESERVA
(
    @ID_RESERVA      UNIQUEIDENTIFIER,
    @ID_EVENTO       UNIQUEIDENTIFIER,
    @TOPIC           VARCHAR(100),
    @ID_USUARIO      INT = NULL,
    @DUPLICADO       BIT = 0 OUTPUT,
    @ESTADO_ANTERIOR VARCHAR(20) = NULL OUTPUT
)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET @DUPLICADO = 0;

    IF @ID_RESERVA IS NULL OR @ID_EVENTO IS NULL
        THROW 50003, 'La confirmación debe traer la reserva y el evento.', 1;

    BEGIN TRY
        BEGIN TRANSACTION;

        IF EXISTS (SELECT 1 FROM MENSAJE_PROCESADO WITH (UPDLOCK, HOLDLOCK) WHERE ID_EVENTO = @ID_EVENTO)
        BEGIN
            SET @DUPLICADO = 1;
            COMMIT TRANSACTION;
            RETURN;
        END

        SELECT @ESTADO_ANTERIOR = ESTADO
        FROM RESERVA_STOCK WITH (UPDLOCK, HOLDLOCK)
        WHERE ID_RESERVA = @ID_RESERVA;

        IF @ESTADO_ANTERIOR IS NULL
            THROW 50004, 'La reserva no existe.', 1;

        INSERT INTO MENSAJE_PROCESADO (ID_EVENTO, TOPIC) VALUES (@ID_EVENTO, @TOPIC);

        IF @ESTADO_ANTERIOR = 'CONFIRMADA'
        BEGIN
            COMMIT TRANSACTION;
            RETURN;
        END

        -- La reserva venció y su stock se devolvió, pero la venta sí se guardó:
        -- se vuelve a descontar para que el stock refleje lo vendido (puede quedar negativo y se registra en el log).
        IF @ESTADO_ANTERIOR = 'LIBERADA'
        BEGIN
            UPDATE P
            SET P.STOCK = P.STOCK - D.CANTIDAD,
                P.ID_USUARIO_MODIFICACION = @ID_USUARIO,
                P.FECHA_MODIFICACION = SYSUTCDATETIME()
            FROM PRODUCTO_STOCK P
            INNER JOIN RESERVA_STOCK_DETALLE D ON D.ID_PRODUCTO = P.ID_PRODUCTO
            WHERE D.ID_RESERVA = @ID_RESERVA;
        END

        UPDATE RESERVA_STOCK
        SET ESTADO = 'CONFIRMADA', FECHA_CIERRE = SYSUTCDATETIME()
        WHERE ID_RESERVA = @ID_RESERVA;

        -- Historial de movimientos: una SALIDA por producto vendido
        INSERT INTO MOVIMIENTO_STOCK (ID_PRODUCTO, TIPO, CANTIDAD, REFERENCIA, ID_USUARIO_CREACION)
        SELECT D.ID_PRODUCTO, 'SALIDA', D.CANTIDAD, R.REFERENCIA, ISNULL(@ID_USUARIO, R.ID_USUARIO)
        FROM RESERVA_STOCK_DETALLE D
        INNER JOIN RESERVA_STOCK R ON R.ID_RESERVA = D.ID_RESERVA
        WHERE D.ID_RESERVA = @ID_RESERVA;

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END;
GO

-- ---------------------------------------------------------------------
-- Liberar: devuelve el stock de reservas PENDIENTES.
-- @ID_RESERVA = NULL libera las vencidas (lo usa el proceso en segundo plano).
-- ---------------------------------------------------------------------
CREATE OR ALTER PROCEDURE PA_LIBERAR_RESERVAS
(
    @ID_RESERVA UNIQUEIDENTIFIER = NULL,
    @LOTE       INT = 100,
    @LIBERADAS  INT = 0 OUTPUT
)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET @LIBERADAS = 0;

    BEGIN TRY
        BEGIN TRANSACTION;

        DECLARE @RESERVAS TABLE (ID_RESERVA UNIQUEIDENTIFIER PRIMARY KEY);

        -- READPAST: si otra transacción está confirmando una reserva, no se la espera ni se la toca
        UPDATE TOP (@LOTE) R
        SET R.ESTADO = 'LIBERADA', R.FECHA_CIERRE = SYSUTCDATETIME()
        OUTPUT inserted.ID_RESERVA INTO @RESERVAS
        FROM RESERVA_STOCK R WITH (UPDLOCK, READPAST)
        WHERE R.ESTADO = 'PENDIENTE'
          AND (   (@ID_RESERVA IS NOT NULL AND R.ID_RESERVA = @ID_RESERVA)
               OR (@ID_RESERVA IS NULL AND R.FECHA_EXPIRA < SYSUTCDATETIME()));

        UPDATE P
        SET P.STOCK = P.STOCK + T.CANTIDAD,
            P.FECHA_MODIFICACION = SYSUTCDATETIME()
        FROM PRODUCTO_STOCK P
        INNER JOIN (
            SELECT D.ID_PRODUCTO, SUM(D.CANTIDAD) AS CANTIDAD
            FROM RESERVA_STOCK_DETALLE D
            INNER JOIN @RESERVAS X ON X.ID_RESERVA = D.ID_RESERVA
            GROUP BY D.ID_PRODUCTO
        ) T ON T.ID_PRODUCTO = P.ID_PRODUCTO;

        SELECT @LIBERADAS = COUNT(*) FROM @RESERVAS;

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END;
GO
