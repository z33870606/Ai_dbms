using static TableMint.Application.Templates.TemplateField;

namespace TableMint.Application.Templates;

public static partial class TemplateCatalog
{
    /// <summary>
    /// 進銷存：供應商、商品、客戶、出貨單與明細、進貨單與明細，並建好倉管、出貨兩個職務與三個頁面。
    /// 庫存與建議最低庫存都是一般的統計欄（有條件與期間）與計算欄，程式裡沒有寫死補貨規則：
    /// 現有庫存＝期初＋已入庫合計－已出貨合計；建議最低庫存＝日均用量 × 交期＋安全量（經典補貨點），
    /// 日均用量取近 90 天已出貨的數量，出貨少於 10 筆時留空（資料不足，不硬給數字）。
    /// 範例資料是依套用當天往回推算約 6 個月的模擬歷史（<see cref="InventoryHistory"/>）。
    /// </summary>
    private static AppTemplate Inventory()
    {
        var shipped = new TemplateFilter("ship_status", "eq", "shipped");
        var received = new TemplateFilter("po_status", "eq", "received");
        var pending = new TemplateFilter("ship_status", "eq", "pending");
        return new(
            "inventory",
            "進銷存",
            "供應商、商品、出貨、進貨；庫存由進出貨自動計算，並從近 90 天的出貨算出建議最低庫存與還能撐幾天。範例是依套用當天推算約 6 個月的模擬資料（非真實公司）。附倉管、出貨兩個職務與總覽、倉管頁、出貨頁（撿貨單，庫存不夠的標紅），以及可以貼上客戶 LINE 訊息的收件匣。",
            "products",
            [
                new("suppliers", "供應商",
                [
                    Of(Text("supplier_name", "供應商名稱", true)),
                    Of(Text("phone", "電話", max: 30)),
                    Of(Int("lead_days", "交期天數")),
                ]),
                new("products", "商品",
                [
                    Of(Text("product_name", "商品名稱", true)),
                    Of(Text("aliases", "別名", max: 200)),
                    Of(Int("unit_price", "單價 (NT$)")),
                    Link("main_supplier", "主要供應商", "suppliers", required: false),
                    Lookup("lead_days", "交期天數", "main_supplier", "lead_days"),
                    Of(Int("opening_stock", "期初庫存")),
                    Of(Int("safety_days", "安全天數")),
                    Rollup("received_total", "已入庫合計", "purchase_lines", "product_id", "quantity", new(Filters: [received])),
                    Rollup("shipped_total", "已出貨合計", "lines", "product_id", "quantity", new(Filters: [shipped])),
                    Rollup("pending_total", "已訂未出", "lines", "product_id", "quantity", new(Filters: [pending])),
                    Rollup("ship_qty_90", "近90天出貨量", "lines", "product_id", "quantity", new(Filters: [shipped], PeriodField: "ship_date", PeriodDays: 90)),
                    Rollup("ship_count_90", "近90天出貨筆數", "lines", "product_id", "product_id", new(Filters: [shipped], PeriodField: "ship_date", PeriodDays: 90)),
                    Rollup("avg_cost", "平均進價 (NT$)", "purchase_lines", "product_id", "unit_cost", new("avg", [received])),
                    Formula("on_hand", "現有庫存", "IFBLANK({opening_stock}, 0) + {received_total} - {shipped_total}"),
                    Formula("available", "可出貨", "{on_hand} - {pending_total}"),
                    Formula("daily_usage", "日均用量", "IF({ship_count_90} < 10, BLANK(), ROUND({ship_qty_90} / 90, 2))"),
                    Formula("safety_stock", "安全量", "ROUND({daily_usage} * {safety_days}, 0)"),
                    Formula("reorder_point", "建議最低庫存", "ROUND({daily_usage} * {lead_days} + {safety_stock}, 0)"),
                    Formula("shortage", "缺口", "{reorder_point} - {on_hand}"),
                    Formula("days_left", "還能撐幾天", "IF({daily_usage} > 0, ROUND({on_hand} / {daily_usage}, 0), BLANK())"),
                ],
                // 明細先放倉管要看的數字，再放「建議最低庫存怎麼算」的依據；庫存怎麼算與其他收在預設收合的群組。
                ["product_name", "on_hand", "available", "reorder_point", "days_left",
                    "# 建議最低庫存怎麼算", "daily_usage", "lead_days", "safety_stock", "safety_days", "ship_qty_90", "ship_count_90", "main_supplier",
                    "#- 庫存怎麼算", "opening_stock", "received_total", "shipped_total", "pending_total",
                    "#- 其他", "aliases", "unit_price", "avg_cost", "shortage"]),
                new("customers", "客戶",
                [
                    Of(Text("name", "客戶名稱", true)),
                    Of(Text("phone", "電話", max: 30)),
                    Of(Text("address", "地址", max: 200)),
                ]),
                new("shipments", "出貨單",
                [
                    Of(Text("ship_no", "出貨單號", true, 40)),
                    Of(Day("ship_date", "出貨日期", true)),
                    Link("customer_id", "客戶", "customers"),
                    Lookup("customer_phone", "電話", "customer_id", "phone"),
                    Lookup("customer_address", "送貨地址", "customer_id", "address"),
                    Of(Select("status", "狀態", true, ("pending", "待出貨"), ("shipped", "已出貨"), ("cancelled", "已取消"))),
                    Rollup("item_count", "品項數", "lines", "shipment_id", "shipment_id"),
                ]),
                new("lines", "出貨明細",
                [
                    Link("shipment_id", "所屬出貨單", "shipments", detail: true),
                    Link("product_id", "商品", "products"),
                    Lookup("product_name", "商品名稱", "product_id", "product_name"),
                    Of(Int("quantity", "數量", true, 1)),
                    Lookup("ship_status", "出貨狀態", "shipment_id", "status"),
                    Lookup("ship_date", "出貨日期", "shipment_id", "ship_date"),
                    Of(Text("note", "備註", max: 200)),
                ]),
                new("purchases", "進貨單",
                [
                    Of(Text("po_no", "進貨單號", true, 40)),
                    Of(Day("po_date", "進貨日期", true)),
                    Link("supplier_id", "供應商", "suppliers"),
                    Of(Select("status", "狀態", true, ("pending", "待到貨"), ("received", "已入庫"))),
                    Rollup("item_count", "品項數", "purchase_lines", "purchase_id", "purchase_id"),
                    Rollup("amount", "金額 (NT$)", "purchase_lines", "purchase_id", "subtotal"),
                ]),
                new("purchase_lines", "進貨明細",
                [
                    Link("purchase_id", "所屬進貨單", "purchases", detail: true),
                    Link("product_id", "商品", "products"),
                    Lookup("product_name", "商品名稱", "product_id", "product_name"),
                    Of(Int("quantity", "數量", true, 1)),
                    Of(Int("unit_cost", "進價 (NT$)")),
                    Formula("subtotal", "小計 (NT$)", "{quantity} * {unit_cost}"),
                    Lookup("po_status", "進貨狀態", "purchase_id", "status"),
                ]),
            ],
            [
                new("products", "今天要補", [new("shortage", "gt", 0)], [new("days_left"), new("shortage", "desc")]),
                new("products", "資料不足", [new("ship_count_90", "lt", 10)], [new("product_name")]),
                new("shipments", "今天的出貨單", [new("ship_date", "eq", "today")], [new("ship_no")]),
                new("purchases", "待到貨", [new("status", "eq", "pending")], [new("po_date")]),
            ],
            InventoryHistory.Rows(),
            Roles: ["倉管", "出貨"],
            Pages:
            [
                new("總覽", null,
                [
                    new("shipments", "kpi", "今天待出貨", Filters: [new("ship_date", "eq", "today"), new("status", "eq", "pending")]),
                    new("products", "kpi", "今天要補", Filters: [new("shortage", "gt", 0)], Alert: true),
                    new("shipments", "kpi", "逾期未出貨", Filters: [new("ship_date", "lt", "today"), new("status", "eq", "pending")], Alert: true),
                    new("shipments", "list", "今天的出貨單", Filters: [new("ship_date", "eq", "today")], Size: "large",
                        Sorts: [new("ship_no")], Columns: ["ship_no", "customer_id", "status", "item_count"]),
                ]),
                new("倉管頁", ["倉管"],
                [
                    new("products", "kpi", "今天要補", Filters: [new("shortage", "gt", 0)], Alert: true),
                    new("purchases", "kpi", "待到貨的進貨單", Filters: [new("status", "eq", "pending")]),
                    new("products", "kpi", "資料不足、沒有建議值", Filters: [new("ship_count_90", "lt", 10)]),
                    // 主角：現有庫存低於建議最低庫存的商品，最快撐不住的排前面；點一筆，右邊看建議最低庫存怎麼算。
                    new("products", "list", "今天要補", Filters: [new("shortage", "gt", 0)], Size: "wide", Key: "restock",
                        Sorts: [new("days_left"), new("shortage", "desc")], Columns: ["product_name", "on_hand", "daily_usage", "days_left", "reorder_point"]),
                    new("products", "detail", "商品明細", Size: "small", Follow: "restock"),
                    new("products", "list", "資料不足、沒有建議值（近 90 天出貨少於 10 筆）", Filters: [new("ship_count_90", "lt", 10)], Size: "medium",
                        Sorts: [new("product_name")], Columns: ["product_name", "on_hand", "ship_count_90"]),
                    new("purchases", "list", "待到貨的進貨單", Filters: [new("status", "eq", "pending")], Size: "medium",
                        Sorts: [new("po_date")], Columns: ["po_no", "supplier_id", "po_date", "item_count"]),
                ]),
                // 出貨人員的工作：今天要出哪幾張 → 這張出什麼 → 夠不夠 → 出完標記。
                // 左邊是要出的單（今天與逾期的待出貨；已出貨的另外列），右邊是選中那張的撿貨單與品項，數量比庫存多的標紅。
                new("出貨頁", ["出貨"],
                [
                    new("shipments", "list", "要出貨的單", Filters: [new("ship_date", "lte", "today"), new("status", "eq", "pending")], Size: "small", Key: "todo",
                        Sorts: [new("ship_date"), new("ship_no")], Columns: ["ship_no", "customer_id", "ship_date", "item_count"],
                        Labels: new Dictionary<string, string> { ["ship_no"] = "單號", ["ship_date"] = "日期", ["item_count"] = "品項" }),
                    new("shipments", "detail", "撿貨單", Size: "wide", Follow: "todo", Summary: true,
                        Columns: ["customer_id", "customer_phone", "customer_address", "ship_date", "ship_no"],
                        Labels: new Dictionary<string, string> { ["customer_address"] = "地址", ["ship_no"] = "單號" },
                        Actions: [new("標為已出貨", "status", "shipped")]),
                    new("shipments", "list", "今天已出貨", Filters: [new("ship_date", "eq", "today"), new("status", "eq", "shipped")], Size: "small",
                        Sorts: [new("ship_no")], Columns: ["ship_no", "customer_id"], Labels: new Dictionary<string, string> { ["ship_no"] = "單號" }),
                    new("lines", "list", "品項", Size: "wide", Key: "items", Follow: "todo", FollowField: "shipment_id",
                        Columns: ["product_id", "quantity", "note"], Linked: [new("product_id", "on_hand")],
                        Labels: new Dictionary<string, string> { ["product_id/on_hand"] = "庫存" },
                        Highlights: [new("quantity", "gt", Compare: "product_id/on_hand")]),
                ]),
            ],
            Inbox: new("customers", "name",
                "shipments", "customer_id", "ship_no", "ship_date", "status", "pending", "cancelled",
                "lines", "shipment_id", "product_id", "quantity", "note",
                "products", "product_name", "aliases", "available",
                InventoryHistory.Messages));
    }

    /// <summary>
    /// 進銷存的模擬歷史：從套用當天往前 180 天，逐日模擬每樣商品的出貨（不會出超過庫存）與補貨（低於叫貨點就向主要供應商下單、交期後入庫）。
    /// 用固定種子的簡單亂數產生，每次套用內容相同，日期依套用當天推算。刻意安排：
    /// A4 影印紙、碳粉匣、便利貼最後一段時間沒叫貨而低於建議最低庫存；釘書機、標籤貼紙出貨少於 10 筆（資料不足）；
    /// 有一筆便利貼進貨的進價多打一個 0；另有今天待出貨、逾期未出貨、明天出貨的單與一張待到貨的進貨單。
    /// </summary>
    private static class InventoryHistory
    {
        private const int Days = 180;

        private sealed record Supplier(string Ref, string Name, string Phone, int Lead);

        /// <param name="Freq">每天出貨的機率。</param>
        /// <param name="StopDays">最後幾天不再叫貨（讓它缺貨）。</param>
        /// <param name="Target">缺貨品項最後至少剩多少（前幾天緊急進一點貨）。</param>
        private sealed record Product(string Ref, string Name, int Price, string Supplier, double Freq, int QtyMin, int QtyMax,
            int Opening, int ReorderLevel, int OrderQty, int StopDays = 0, int Target = 0, string? Aliases = null);

        /// <summary>
        /// 收件匣的示範訊息（虛構）：下單、改單、補送、歧義的「白紙」（A4 或 B4）、取消、問候。
        /// 對應下面為晨光設計工作室、向陽補習班、綠野咖啡安排的未出貨訂單。
        /// </summary>
        public static readonly IReadOnlyList<TableMint.Application.Inbox.InboxSample> Messages =
        [
            new("LINE 群組：晨光設計工作室", "老闆早～\n明天再幫我們送白紙 10 箱、原子筆 2 盒\n上次少送的資料夾 5 個一起補\n還有原子筆改 5 盒，資料夾不變\n謝謝！"),
            new("LINE 群組：晨光設計工作室", "後天白紙再 6 箱，謝謝"),
            new("LINE 群組：向陽補習班", "週五送白紙 8 箱"),
            new("LINE 群組：綠野咖啡", "那批便利貼先不用了，謝謝"),
            new("LINE 群組：安心牙醫診所", "好的 收到 謝謝老闆 👍"),
        ];

        /// <summary>與調參用的腳本相同的線性同餘亂數，確保每次結果一樣。</summary>
        private sealed class Lcg(long seed)
        {
            private long state = seed;

            public double Next()
            {
                state = (state * 1103515245 + 12345) % 2147483648;
                return state / 2147483648.0;
            }

            public int Between(int min, int max) => min + (int)(Next() * (max - min + 1));
        }

        public static IReadOnlyList<TemplateRow> Rows()
        {
            Supplier[] suppliers =
            [
                new("paper_co", "大同紙業", "0227110001", 5),
                new("stationery", "永豐文具批發", "0422110002", 3),
                new("office", "宏達辦公耗材", "0722110003", 10),
            ];
            Product[] products =
            [
                new("paper", "A4 影印紙（箱）", 650, "paper_co", 0.25, 4, 6, 40, 20, 30, StopDays: 24, Aliases: "白紙、影印紙、A4"),
                new("toner", "碳粉匣", 2200, "office", 0.18, 1, 3, 12, 6, 8, StopDays: 45, Target: 2, Aliases: "碳粉"),
                new("pen", "原子筆（盒）", 180, "stationery", 0.2, 2, 6, 30, 10, 24, Aliases: "筆"),
                new("folder", "資料夾", 25, "stationery", 0.3, 5, 15, 120, 40, 100, Aliases: "L夾"),
                new("sticky", "便利貼", 45, "stationery", 0.3, 3, 7, 40, 15, 30, StopDays: 14, Target: 6, Aliases: "N次貼"),
                new("stapler", "釘書機", 160, "stationery", 0.07, 1, 3, 15, 4, 10, Aliases: "訂書機"),
                new("marker", "白板筆（盒）", 220, "office", 0.2, 2, 5, 25, 10, 20),
                new("label", "標籤貼紙", 120, "paper_co", 0.05, 1, 4, 20, 3, 10, Aliases: "標籤"),
            ];
            (string Ref, string Name, string Phone, string Address)[] customers =
            [
                ("studio", "晨光設計工作室", "0227001234", "台北市信義區示範路 10 號"),
                ("cafe", "綠野咖啡", "0422001234", "台中市西區範例街 5 號"),
                ("clinic", "安心牙醫診所", "0722001234", "高雄市前鎮區測試路 88 號"),
                ("school", "向陽補習班", "0337001234", "桃園市中壢區樣本路 21 號"),
            ];

            var rng = new Lcg(20261128);
            var stock = products.ToDictionary(product => product.Ref, product => product.Opening);
            var onOrder = products.ToDictionary(product => product.Ref, _ => 0);
            var arrivals = new List<(int Day, string Product, int Qty)>();
            var shipLines = new List<(int Day, string Product, int Qty)>();
            var orders = new List<(int Day, int Arrive, string Supplier, string Product, int Qty)>();
            for (var day = 1 - Days; day <= 0; day++)
            {
                foreach (var arrival in arrivals.Where(arrival => arrival.Day == day))
                {
                    stock[arrival.Product] += arrival.Qty;
                    onOrder[arrival.Product] -= arrival.Qty;
                }

                foreach (var product in products)
                {
                    if (rng.Next() < product.Freq)
                    {
                        var qty = Math.Min(rng.Between(product.QtyMin, product.QtyMax), stock[product.Ref]);
                        if (qty > 0)
                        {
                            stock[product.Ref] -= qty;
                            shipLines.Add((day, product.Ref, qty));
                        }
                    }

                    if (stock[product.Ref] + onOrder[product.Ref] <= product.ReorderLevel && day <= -product.StopDays)
                    {
                        var lead = suppliers.Single(supplier => supplier.Ref == product.Supplier).Lead;
                        arrivals.Add((day + lead, product.Ref, product.OrderQty));
                        onOrder[product.Ref] += product.OrderQty;
                        orders.Add((day, day + lead, product.Supplier, product.Ref, product.OrderQty));
                    }
                }
            }

            // 缺貨品項前幾天緊急進一點，最後剩下 Target（仍低於建議最低庫存）。
            foreach (var product in products.Where(product => stock[product.Ref] < product.Target))
            {
                var lead = suppliers.Single(supplier => supplier.Ref == product.Supplier).Lead;
                orders.Add((-2 - lead, -2, product.Supplier, product.Ref, product.Target - stock[product.Ref]));
            }

            var rows = new List<TemplateRow>();
            rows.AddRange(suppliers.Select(supplier => Row("suppliers", supplier.Ref,
                ("supplier_name", supplier.Name), ("phone", supplier.Phone), ("lead_days", supplier.Lead))));
            rows.AddRange(products.Select(product => Row("products", product.Ref,
                ("product_name", product.Name), ("aliases", product.Aliases), ("unit_price", product.Price), ("main_supplier", Ref("suppliers", product.Supplier)),
                ("opening_stock", product.Opening), ("safety_days", 7))));
            // B4 影印紙不在模擬歷史裡（沒有出貨紀錄，列在資料不足）；和 A4 一樣常被叫「白紙」，用來示範收件匣的歧義。
            rows.Add(Row("products", "b4", ("product_name", "B4 影印紙（箱）"), ("aliases", "白紙、影印紙、B4"), ("unit_price", 780),
                ("main_supplier", Ref("suppliers", "paper_co")), ("opening_stock", 30), ("safety_days", 7)));
            rows.AddRange(customers.Select(customer => Row("customers", customer.Ref,
                ("name", customer.Name), ("phone", customer.Phone), ("address", customer.Address))));

            // 出貨：同一天的品項開成一張單（品項多時分兩張），客戶輪流。
            var shipmentNo = 0;
            void Shipment(int day, string status, params (string Product, int Qty)[] items)
            {
                var id = $"s{++shipmentNo}";
                rows.Add(Row("shipments", id, ("ship_no", $"SH-{shipmentNo:0000}"), ("ship_date", new TemplateDays(day)),
                    ("customer_id", Ref("customers", customers[shipmentNo % customers.Length].Ref)), ("status", status)));
                rows.AddRange(items.Select(item => Row("lines", null,
                    ("shipment_id", Ref("shipments", id)), ("product_id", Ref("products", item.Product)), ("quantity", item.Qty))));
            }

            foreach (var group in shipLines.GroupBy(line => line.Day).OrderBy(group => group.Key))
            {
                var items = group.Select(line => (line.Product, line.Qty)).ToArray();
                if (items.Length >= 3)
                {
                    Shipment(group.Key, "shipped", items[..(items.Length / 2)]);
                    Shipment(group.Key, "shipped", items[(items.Length / 2)..]);
                }
                else
                {
                    Shipment(group.Key, "shipped", items);
                }
            }

            // 還沒出的單不扣庫存：今天兩張（第二張的碳粉匣比庫存多，出貨頁會標紅）、逾期一張、明天一張。
            Shipment(0, "pending", ("paper", 3), ("pen", 2));
            Shipment(0, "pending", ("sticky", 4), ("toner", 3));

            Shipment(-2, "pending", ("stapler", 1));
            Shipment(1, "pending", ("folder", 10));

            // 收件匣示範用：指定客戶的未出貨訂單（之後幾天出貨，不影響今天與逾期的數字）。
            void Order(int day, string customer, params (string Product, int Qty)[] items)
            {
                var id = $"s{++shipmentNo}";
                rows.Add(Row("shipments", id, ("ship_no", $"SH-{shipmentNo:0000}"), ("ship_date", new TemplateDays(day)),
                    ("customer_id", Ref("customers", customer)), ("status", "pending")));
                rows.AddRange(items.Select(item => Row("lines", null,
                    ("shipment_id", Ref("shipments", id)), ("product_id", Ref("products", item.Product)), ("quantity", item.Qty))));
            }

            Order(2, "studio", ("pen", 10), ("paper", 2), ("folder", 20));
            Order(3, "school", ("b4", 5), ("marker", 3));
            Order(4, "cafe", ("sticky", 6));

            // 進貨：同一天向同一家供應商下的單合成一張；日期是到貨日（還沒到的是預計到貨，狀態待到貨）。
            var purchaseNo = 0;
            var typoDone = false;
            foreach (var group in orders.GroupBy(order => (order.Day, order.Arrive, order.Supplier)).OrderBy(group => group.Key.Day))
            {
                var id = $"p{++purchaseNo}";
                var arrived = group.Key.Arrive <= 0;
                rows.Add(Row("purchases", id, ("po_no", $"PO-{purchaseNo:000}"), ("po_date", new TemplateDays(group.Key.Arrive)),
                    ("supplier_id", Ref("suppliers", group.Key.Supplier)), ("status", arrived ? "received" : "pending")));
                foreach (var order in group)
                {
                    var cost = (int)Math.Round(products.Single(product => product.Ref == order.Product).Price * 0.6);
                    // 刻意留一筆打錯的進價（多打一個 0），之後可以用來展示找出異常。
                    if (!typoDone && arrived && order.Product == "sticky" && order.Day >= -90)
                    {
                        cost *= 10;
                        typoDone = true;
                    }

                    rows.Add(Row("purchase_lines", null, ("purchase_id", Ref("purchases", id)),
                        ("product_id", Ref("products", order.Product)), ("quantity", order.Qty), ("unit_cost", cost)));
                }
            }

            return rows;
        }
    }
}
