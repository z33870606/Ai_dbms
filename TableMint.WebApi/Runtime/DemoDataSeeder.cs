using System.Text.Json;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;

namespace TableMint.WebApi.Runtime;

/// <summary>
/// 在目前 Workspace 建立一組訂單主從範例。資料仍是一般 Table 與 Record，不另建 SQL 表。
/// </summary>
public sealed class DemoDataSeeder(
    TableManagement tables,
    RecordManagement records)
{
    public static readonly string[] TableNames = ["客戶名單", "商品目錄", "訂單主檔", "訂單明細"];

    /// <returns>已建立時為 true；這組表已經在工作區裡則為 false。</returns>
    public async Task<bool> SeedAsync(CancellationToken cancellationToken = default)
    {
        var existing = await tables.ListAsync(cancellationToken);
        if (existing.Any(table => TableNames.Contains(table.Name)))
        {
            return false;
        }

        var customers = await tables.CreateAsync(
            new CreateTableRequest(
                "客戶名單",
                [
                    AddFieldRequest.Text("name", "姓名", true, 1, maxLength: 100),
                    AddFieldRequest.Text("phone", "電話", true, 2, maxLength: 30),
                    AddFieldRequest.SingleSelect(
                        "gender",
                        "性別",
                        false,
                        3,
                        [
                            new SelectOption("male", "男", true),
                            new SelectOption("female", "女", true),
                        ]),
                    AddFieldRequest.Text("city", "常用縣市", false, 4, maxLength: 50),
                ]),
            cancellationToken);
        var customerIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var (name, phone, gender, city) in new[]
        {
            ("溫立誠", "0928033939", "male", "桃園市"),
            ("阿成", "0912345678", "male", "台南市"),
            ("莊雅雯", "0933111222", "female", "台南市"),
            ("何思妤", "0955666777", "female", "台北市"),
        })
        {
            var record = await records.CreateAsync(
                customers.Id,
                new CreateRecordRequest(JsonSerializer.SerializeToElement(new
                {
                    name,
                    phone,
                    gender,
                    city,
                })),
                cancellationToken);
            customerIds[name] = record.Id;
        }

        var products = await tables.CreateAsync(
            new CreateTableRequest(
                "商品目錄",
                [
                    AddFieldRequest.Text("product_name", "商品名稱", true, 1, maxLength: 100),
                    AddFieldRequest.SingleSelect(
                        "category",
                        "商品類別",
                        true,
                        2,
                        [
                            new SelectOption("audio", "音訊設備", true),
                            new SelectOption("cable", "行動配件", true),
                            new SelectOption("3c", "3C配件", true),
                            new SelectOption("office", "辦公用品", true),
                        ]),
                    AddFieldRequest.Number(
                        "unit_price",
                        "標準單價 (NT$)",
                        true,
                        3,
                        NumberMode.Integer,
                        min: 0),
                ]),
            cancellationToken);
        var productIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var (name, category, price) in new (string Name, string Category, int Price)[]
        {
            ("藍牙耳機", "audio", 2490),
            ("充電線", "cable", 199),
            ("網路攝影機", "3c", 1590),
            ("桌上型麥克風", "audio", 2190),
            ("筆記型電腦支架", "office", 450),
        })
        {
            var record = await records.CreateAsync(
                products.Id,
                new CreateRecordRequest(JsonSerializer.SerializeToElement(new
                {
                    product_name = name,
                    category,
                    unit_price = price,
                })),
                cancellationToken);
            productIds[name] = record.Id;
        }

        var nameField = customers.Fields.Single(field => field.FieldKey == "name");
        var phoneField = customers.Fields.Single(field => field.FieldKey == "phone");
        var orders = await tables.CreateAsync(
            new CreateTableRequest(
                "訂單主檔",
                [
                    AddFieldRequest.Text("order_no", "訂單編號", true, 1, maxLength: 40),
                    AddFieldRequest.Date("order_date", "訂購日期", true, 2),
                    AddFieldRequest.Link("customer_id", "客戶", true, 3, customers.Id),
                ]),
            cancellationToken);
        var customerLink = orders.Fields.Single(field => field.FieldKey == "customer_id");
        orders = await AddLookup(orders, "customer_name", "客戶姓名", customerLink.Id, nameField.Id, cancellationToken);
        orders = await AddLookup(orders, "customer_phone", "客戶電話", customerLink.Id, phoneField.Id, cancellationToken);
        orders = await tables.AddFieldAsync(
            orders.Id,
            AddFieldRequest.Text("shipping_city", "配送縣市", false, orders.Version, maxLength: 50),
            cancellationToken);
        orders = await tables.AddFieldAsync(
            orders.Id,
            AddFieldRequest.SingleSelect(
                "payment_method",
                "付款方式",
                true,
                orders.Version,
                [
                    new SelectOption("transfer", "轉帳", true),
                    new SelectOption("cod", "貨到付款", true),
                    new SelectOption("linepay", "LINE Pay", true),
                ]),
            cancellationToken);
        orders = await tables.AddFieldAsync(
            orders.Id,
            AddFieldRequest.SingleSelect(
                "status",
                "訂單狀態",
                true,
                orders.Version,
                [
                    new SelectOption("pending", "待付款", true),
                    new SelectOption("shipped", "已出貨", true),
                    new SelectOption("done", "已完成", true),
                ]),
            cancellationToken);
        orders = await tables.AddFieldAsync(
            orders.Id,
            AddFieldRequest.Number(
                "total_amount",
                "訂單總金額 (NT$)",
                false,
                orders.Version,
                NumberMode.Integer,
                min: 0),
            cancellationToken);

        var orderIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var order in new[]
        {
            new { No = "ORD20260100", Date = "2026-01-15", Customer = "溫立誠", City = "桃園市", Pay = "transfer", Status = "pending", Total = 2689 },
            new { No = "ORD20260099", Date = "2026-01-12", Customer = "阿成", City = "台南市", Pay = "cod", Status = "shipped", Total = 4530 },
            new { No = "ORD20260098", Date = "2026-01-08", Customer = "莊雅雯", City = "台南市", Pay = "linepay", Status = "done", Total = 2588 },
            new { No = "ORD20260097", Date = "2026-01-20", Customer = "何思妤", City = "台北市", Pay = "transfer", Status = "pending", Total = 2490 },
        })
        {
            var record = await records.CreateAsync(
                orders.Id,
                new CreateRecordRequest(JsonSerializer.SerializeToElement(new
                {
                    order_no = order.No,
                    order_date = order.Date,
                    customer_id = customerIds[order.Customer].ToString("D"),
                    shipping_city = order.City,
                    payment_method = order.Pay,
                    status = order.Status,
                    total_amount = order.Total,
                })),
                cancellationToken);
            orderIds[order.No] = record.Id;
        }

        var productName = products.Fields.Single(field => field.FieldKey == "product_name");
        var productCategory = products.Fields.Single(field => field.FieldKey == "category");
        var productPrice = products.Fields.Single(field => field.FieldKey == "unit_price");
        var lines = await tables.CreateAsync(
            new CreateTableRequest(
                "訂單明細",
                [
                    AddFieldRequest.Link("order_id", "所屬訂單", true, 1, orders.Id),
                    AddFieldRequest.Link("product_id", "商品", true, 2, products.Id),
                ]),
            cancellationToken);
        var productLink = lines.Fields.Single(field => field.FieldKey == "product_id");
        lines = await AddLookup(lines, "product_name", "商品名稱", productLink.Id, productName.Id, cancellationToken);
        lines = await AddLookup(lines, "product_category", "商品類別", productLink.Id, productCategory.Id, cancellationToken);
        lines = await AddLookup(lines, "unit_price", "標準單價 (NT$)", productLink.Id, productPrice.Id, cancellationToken);
        lines = await tables.AddFieldAsync(
            lines.Id,
            AddFieldRequest.Number("quantity", "數量", true, lines.Version, NumberMode.Integer, min: 1),
            cancellationToken);
        await tables.AddFieldAsync(
            lines.Id,
            AddFieldRequest.Number("subtotal", "小計 (NT$)", true, lines.Version, NumberMode.Integer, min: 0),
            cancellationToken);

        foreach (var line in new[]
        {
            new { Order = "ORD20260100", Product = "充電線", Quantity = 1, Subtotal = 199 },
            new { Order = "ORD20260100", Product = "藍牙耳機", Quantity = 1, Subtotal = 2490 },
            new { Order = "ORD20260099", Product = "藍牙耳機", Quantity = 1, Subtotal = 2490 },
            new { Order = "ORD20260099", Product = "網路攝影機", Quantity = 1, Subtotal = 1590 },
            new { Order = "ORD20260099", Product = "筆記型電腦支架", Quantity = 1, Subtotal = 450 },
            new { Order = "ORD20260098", Product = "桌上型麥克風", Quantity = 1, Subtotal = 2190 },
            new { Order = "ORD20260098", Product = "充電線", Quantity = 2, Subtotal = 398 },
            new { Order = "ORD20260097", Product = "網路攝影機", Quantity = 1, Subtotal = 1590 },
            new { Order = "ORD20260097", Product = "筆記型電腦支架", Quantity = 2, Subtotal = 900 },
        })
        {
            await records.CreateAsync(
                lines.Id,
                new CreateRecordRequest(JsonSerializer.SerializeToElement(new
                {
                    order_id = orderIds[line.Order].ToString("D"),
                    product_id = productIds[line.Product].ToString("D"),
                    quantity = line.Quantity,
                    subtotal = line.Subtotal,
                })),
                cancellationToken);
        }

        return true;
    }

    private async Task<TableView> AddLookup(
        TableView table,
        string fieldKey,
        string label,
        Guid sourceFieldId,
        Guid targetFieldId,
        CancellationToken cancellationToken) =>
        await tables.AddFieldAsync(
            table.Id,
            AddFieldRequest.Lookup(
                fieldKey,
                label,
                required: false,
                table.Version,
                sourceFieldId,
                targetFieldId),
            cancellationToken);
}
