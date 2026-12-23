namespace Domain.Model.Dto
{
    public class ProductoStockDto
    {
        public int Id_Producto { get; set; }
        public int Stock { get; set; }
        public decimal? Precio_Compra { get; set; }
        public decimal? Precio_Venta { get; set; }
    }
}
