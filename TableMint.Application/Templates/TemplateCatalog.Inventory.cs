using static TableMint.Application.Templates.TemplateField;

namespace TableMint.Application.Templates;

public static partial class TemplateCatalog
{
    /// <summary>
    /// 進銷存：供應商、商品、客戶、出貨單與明細、進貨單與明細、請購單、庫存調整，並建好倉管、出貨、業務、老闆四個職務與各自的頁面。
    /// 庫存與建議最低庫存都是一般的統計欄（有條件與期間）與計算欄，程式裡沒有寫死補貨規則：
    /// 現有庫存＝期初＋已入庫合計－已出貨合計＋調整合計；建議最低庫存＝日均用量 × 交期＋安全量（經典補貨點），
    /// 日均用量取近 90 天已出貨的數量，出貨少於 10 筆時留空（資料不足，不硬給數字）。
    /// 範例資料是依套用當天往回推算約 6 個月的模擬歷史（<see cref="InventoryHistory"/>）。
    /// </summary>
    private static AppTemplate Inventory()
    {
        var shipped = new TemplateFilter("ship_status", "eq", "shipped");
        var received = new TemplateFilter("po_status", "eq", "received");
        var pending = new TemplateFilter("ship_status", "eq", "pending");
        var poPending = new TemplateFilter("po_status", "eq", "pending");
        // 缺貨（2026-12-01 確認）＝還沒出貨的單裡，這一行商品的可出貨是負的（全部未出的單加起來比現有庫存多），畫面寫「庫存不夠出」；
        // 已出貨、已取消的單不算。
        // 出貨頁的標紅是另一件事：這一行數量比現有庫存多。
        var short_ = new TemplateFilter("product_available", "lt", 0);
        return new(
            "inventory",
            "進銷存",
            "商品、出貨、進貨，庫存由單據自動計算，告訴你什麼快沒了、該叫多少。附老闆、業務、倉管、出貨四個角色的頁面與收件匣，範例是約 6 個月的模擬資料。",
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
                    // 最高庫存（手填，2026-12-01）：補貨補到這個量。範例資料＝模擬時的叫貨點＋每次叫貨量。
                    Of(Int("max_stock", "最高庫存")),
                    Rollup("received_total", "已入庫合計", "purchase_lines", "product_id", "quantity", new(Filters: [received])),
                    Rollup("shipped_total", "已出貨合計", "lines", "product_id", "quantity", new(Filters: [shipped])),
                    Rollup("pending_total", "已訂未出", "lines", "product_id", "quantity", new(Filters: [pending])),
                    Rollup("ship_qty_90", "近90天出貨量", "lines", "product_id", "quantity", new(Filters: [shipped], PeriodField: "ship_date", PeriodDays: 90)),
                    Rollup("ship_count_90", "近90天出貨筆數", "lines", "product_id", "product_id", new(Filters: [shipped], PeriodField: "ship_date", PeriodDays: 90)),
                    Rollup("avg_cost", "平均進價 (NT$)", "purchase_lines", "product_id", "unit_cost", new("avg", [received])),
                    Rollup("on_order", "已叫未到", "purchase_lines", "product_id", "quantity", new(Filters: [poPending])),
                    Rollup("adjust_total", "調整合計", "adjustments", "product_id", "quantity"),
                    Formula("on_hand", "現有庫存", "IFBLANK({opening_stock}, 0) + {received_total} - {shipped_total} + {adjust_total}"),
                    Formula("available", "可出貨", "{on_hand} - {pending_total}"),
                    Formula("daily_usage", "日均用量", "IF({ship_count_90} < 10, BLANK(), ROUND({ship_qty_90} / 90, 2))"),
                    Formula("safety_stock", "安全量", "ROUND({daily_usage} * {safety_days}, 0)"),
                    Formula("reorder_point", "建議最低庫存", "ROUND({daily_usage} * {lead_days} + {safety_stock}, 0)"),
                    Formula("shortage", "缺口", "{reorder_point} - {on_hand}"),
                    Formula("days_left", "還能撐幾天", "IF({daily_usage} > 0, ROUND({on_hand} / {daily_usage}, 0), BLANK())"),
                    // 建議訂購（2026-12-01 確認）＝最高 − 現有 − 已叫未到，小於 0 時給 0；扣掉已叫未到才不會重複請購。
                    Formula("suggest_order", "建議訂購", "IF({max_stock} - {on_hand} - {on_order} > 0, {max_stock} - {on_hand} - {on_order}, 0)"),
                ],
                // 明細先放倉管要看的數字，再放「建議最低庫存怎麼算」的依據；庫存怎麼算與其他收在預設收合的群組。
                ["product_name", "on_hand", "available", "reorder_point", "suggest_order", "days_left",
                    "# 建議訂購怎麼算", "max_stock", "on_order",
                    "# 建議最低庫存怎麼算", "daily_usage", "lead_days", "safety_stock", "safety_days", "ship_qty_90", "ship_count_90", "main_supplier",
                    "#- 庫存怎麼算", "opening_stock", "received_total", "shipped_total", "adjust_total", "pending_total",
                    "#- 其他", "aliases", "unit_price", "avg_cost", "shortage"],
                HiddenTotals: ["unit_price", "avg_cost", "safety_days", "max_stock"]),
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
                    Rollup("short_items", "庫存不夠出的品項", "lines", "shipment_id", "shipment_id", new(Filters: [short_, pending])),
                    // 出貨頁用的「庫存不夠」（2026-12-01）：這張待出貨單裡，數量比商品現有庫存多的品項數（實際拿不出來）。
                    Rollup("over_items", "庫存不夠的品項", "lines", "shipment_id", "shipment_id",
                        new(Filters: [new("quantity", "gt", Compare: "product_on_hand"), pending])),
                    Rollup("amount", "金額 (NT$)", "lines", "shipment_id", "amount"),
                ]),
                new("lines", "出貨明細",
                [
                    Link("shipment_id", "所屬出貨單", "shipments", detail: true),
                    Link("product_id", "商品", "products"),
                    Of(Int("quantity", "數量", true, 1)),
                    Of(Int("unit_price", "單價 (NT$)")),
                    Formula("amount", "金額 (NT$)", "{quantity} * {unit_price}"),
                    Lookup("ship_status", "出貨狀態", "shipment_id", "status"),
                    Lookup("ship_date", "出貨日期", "shipment_id", "ship_date"),
                    Lookup("product_available", "商品可出貨", "product_id", "available"),
                    Lookup("product_on_hand", "商品現有庫存", "product_id", "on_hand"),
                    Of(Text("note", "備註", max: 200)),
                ], HiddenTotals: ["unit_price"]),
                new("purchases", "進貨單",
                [
                    Of(Text("po_no", "進貨單號", true, 40)),
                    Of(Day("po_date", "進貨日期", true)),
                    Of(Day("expected_date", "預計到貨日")),
                    Link("supplier_id", "供應商", "suppliers"),
                    Lookup("supplier_phone", "供應商電話", "supplier_id", "phone"),
                    Of(Select("status", "狀態", true, ("pending", "待到貨"), ("received", "已入庫"))),
                    Rollup("item_count", "品項數", "purchase_lines", "purchase_id", "purchase_id"),
                    Rollup("amount", "金額 (NT$)", "purchase_lines", "purchase_id", "subtotal"),
                ]),
                new("purchase_lines", "進貨明細",
                [
                    Link("purchase_id", "所屬進貨單", "purchases", detail: true),
                    Link("product_id", "商品", "products"),
                    Of(Int("quantity", "數量", true, 1)),
                    Of(Int("unit_cost", "進價 (NT$)")),
                    Formula("subtotal", "小計 (NT$)", "{quantity} * {unit_cost}"),
                    Lookup("po_status", "進貨狀態", "purchase_id", "status"),
                    Lookup("po_expected", "預計到貨日", "purchase_id", "expected_date"),
                ], HiddenTotals: ["unit_cost"]),
                // 倉管在「快沒了」按「請購」建一筆（數量帶建議訂購、供應商帶主要供應商）並送審；老闆核准後，
                // 規則自動建立進貨單（待到貨）與明細，並給倉管一筆「請準備收貨」待辦（2026-12-01 確認：簽核放在請購單）。
                new("requests", "請購單",
                [
                    Link("product_id", "商品", "products"),
                    Of(Int("quantity", "數量", true, 1)),
                    Link("supplier_id", "供應商", "suppliers", required: false),
                    Of(Day("requested_on", "請購日期", true)),
                    Of(Select("status", "狀態", true, ("open", "待處理"), ("ordered", "已下單"))),
                    Of(Text("note", "備註", max: 200)),
                ], Approval: true),
                // 規則交給人的事（第三批第 15 項）：請購核准後「請準備收貨」。連到商品與數量（不連進貨單：
                // 被一般連結參照的表會歸進「基本資料」，進貨單是每天的單據，要留在主要的表）。倉管頁列出待處理的，按「完成」。
                new("todos", "待辦",
                [
                    Of(Text("task", "事項", true, 100)),
                    Link("product_id", "商品", "products", required: false),
                    Of(Int("quantity", "數量")),
                    Of(Text("assignee", "給誰（職務）", max: 40)),
                    Of(Day("created_on", "日期")),
                    Of(Select("status", "狀態", true, ("open", "待處理"), ("done", "完成"))),
                ]),
                // 盤點或報廢的差異（2026-12-01 確認）：數量可正可負，算進現有庫存。按「調整庫存」建一筆再填數量。
                new("adjustments", "庫存調整",
                [
                    Link("product_id", "商品", "products"),
                    Of(Int("quantity", "調整數量（可負）", min: null)),
                    Of(Day("adjusted_on", "日期", true)),
                    Of(Text("reason", "原因", max: 200)),
                ]),
            ],
            [
                new("products", "今天要補", [new("shortage", "gt", 0)], [new("days_left"), new("shortage", "desc")]),
                new("products", "資料不足", [new("ship_count_90", "lt", 10)], [new("product_name")]),
                new("shipments", "今天的出貨單", [new("ship_date", "eq", "today")], [new("ship_no")]),
                new("purchases", "待到貨", [new("status", "eq", "pending")], [new("po_date")]),
            ],
            InventoryHistory.Rows(),
            Roles: ["倉管", "出貨", "業務", "老闆"],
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
                // 倉管第一眼：今天要進什麼、要出什麼、什麼快沒了、哪些逾期。中間是快沒了的商品與選中那樣的來龍去脈（含請購、調整庫存），
                // 下方是今天要進（每張可以按入庫）與逾期未到（附供應商電話）。採購的「要補」「逾期未到」先併在這頁。
                new("倉管頁", ["倉管"],
                [
                    new("purchases", "kpi", "今天要進", Filters: [new("status", "eq", "pending"), new("expected_date", "eq", "today")], Size: "quarter", Unit: "張進貨單今天到"),
                    new("shipments", "kpi", "今天要出", Filters: [new("status", "eq", "pending"), new("ship_date", "lte", "today")], Size: "quarter", Unit: "張出貨單（含逾期）"),
                    new("products", "kpi", "快沒了", Filters: [new("shortage", "gt", 0)], Size: "quarter", Alert: true, Unit: "項低於最低庫存"),
                    new("purchases", "kpi", "逾期未到", Filters: [new("status", "eq", "pending"), new("expected_date", "lt", "today")], Size: "quarter", Alert: true, Unit: "張進貨單過了預計到貨日"),
                    new("todos", "list", "待辦", Filters: [new("status", "eq", "open"), new("assignee", "eq", "倉管")], Size: "large",
                        Sorts: [new("created_on")], Columns: ["task", "product_id", "quantity", "created_on"],
                        Labels: new Dictionary<string, string> { ["product_id"] = "商品", ["created_on"] = "日期" },
                        Actions: [new("完成", "status", "done")], Empty: "沒有待辦", Limit: 5),
                    new("purchases", "list", "今天要進", Filters: [new("status", "eq", "pending"), new("expected_date", "eq", "today")], Size: "medium",
                        Sorts: [new("po_no")], Columns: ["po_no", "supplier_id", "item_count"],
                        Labels: new Dictionary<string, string> { ["po_no"] = "單號", ["item_count"] = "品項" },
                        Actions: [new("入庫", "status", "received")], Empty: "今天沒有要進的貨"),
                    new("purchases", "list", "逾期未到", Filters: [new("status", "eq", "pending"), new("expected_date", "lt", "today")], Size: "medium",
                        Sorts: [new("expected_date")], Columns: ["po_no", "supplier_id", "supplier_phone", "expected_date"],
                        Labels: new Dictionary<string, string> { ["po_no"] = "單號", ["supplier_phone"] = "電話", ["expected_date"] = "預計到貨" },
                        Actions: [new("入庫", "status", "received")], Empty: "沒有逾期未到的進貨"),
                    // 還沒叫貨的排前面，已叫的（已叫未到 > 0）排後面並寫出已叫多少，分得出哪些還沒處理。
                    new("products", "list", "快沒了", Filters: [new("shortage", "gt", 0)], Size: "wide", Key: "restock",
                        Sorts: [new("on_order"), new("days_left"), new("shortage", "desc")], Columns: ["product_name", "on_hand", "available", "reorder_point", "days_left", "on_order"],
                        Labels: new Dictionary<string, string> { ["product_name"] = "商品", ["reorder_point"] = "最低庫存", ["days_left"] = "還能撐（天）", ["on_order"] = "已叫" },
                        Empty: "沒有低於最低庫存的商品"),
                    new("products", "detail", "來龍去脈", Size: "small", Follow: "restock", Summary: true,
                        Columns: ["product_name", "on_hand", "pending_total", "on_order", "reorder_point", "suggest_order", "days_left", "main_supplier"],
                        Labels: new Dictionary<string, string> { ["product_name"] = "商品", ["pending_total"] = "在等它的出貨", ["on_order"] = "已叫未到", ["reorder_point"] = "最低庫存" },
                        Actions:
                        [
                            new("請購", Create: new("requests", [new("product_id", "record"), new("quantity", "field", From: "suggest_order"), new("supplier_id", "field", From: "main_supplier"),
                                new("requested_on", "today"), new("status", "value", "open")])),
                            new("調整庫存", Create: new("adjustments", [new("product_id", "record"), new("adjusted_on", "today"), new("reason", "value", "盤點調整")])),
                        ]),
                    new("lines", "list", "最近出貨（含待出貨）", Size: "medium", Follow: "restock", FollowField: "product_id", Newest: true, Limit: 5,
                        Columns: ["shipment_id", "ship_date", "ship_status", "quantity"],
                        Labels: new Dictionary<string, string> { ["shipment_id"] = "出貨單", ["ship_date"] = "日期", ["ship_status"] = "狀態" },
                        Empty: "這樣商品還沒有出貨紀錄"),
                    new("purchase_lines", "list", "最近進貨（含已叫未到）", Size: "medium", Follow: "restock", FollowField: "product_id", Newest: true, Limit: 5,
                        Columns: ["purchase_id", "po_expected", "po_status", "quantity"],
                        Labels: new Dictionary<string, string> { ["purchase_id"] = "進貨單", ["po_expected"] = "預計到貨", ["po_status"] = "狀態" },
                        Empty: "這樣商品還沒有進貨紀錄"),
                ]),
                // 出貨人員的工作：今天要出哪幾張 → 這張出什麼 → 夠不夠 → 出完標記。上方四張卡（2026-12-01）；
                // 左邊是要出的單（逾期的日期標紅、庫存不夠出的標紅；已出貨的另外列），右邊是選中那張的撿貨單與品項，數量比庫存多的標紅。
                new("出貨頁", ["出貨"],
                [
                    new("shipments", "kpi", "要出貨", Filters: [new("ship_date", "lte", "today"), new("status", "eq", "pending")], Size: "quarter", Unit: "張要出（含逾期）"),
                    new("shipments", "kpi", "庫存不夠", Filters: [new("ship_date", "lte", "today"), new("status", "eq", "pending"), new("over_items", "gt", 0)], Size: "quarter", Alert: true, Unit: "張有品項比現有庫存多"),
                    new("shipments", "kpi", "延遲", Filters: [new("ship_date", "lt", "today"), new("status", "eq", "pending")], Size: "quarter", Alert: true, Unit: "張過了出貨日"),
                    new("shipments", "kpi", "今天已出", Filters: [new("ship_date", "eq", "today"), new("status", "eq", "shipped")], Size: "quarter", Unit: "張今天出完"),
                    new("shipments", "list", "要出貨的單", Filters: [new("ship_date", "lte", "today"), new("status", "eq", "pending")], Size: "small", Key: "todo",
                        Sorts: [new("ship_date"), new("ship_no")], Columns: ["ship_no", "customer_id", "ship_date", "over_items"],
                        Labels: new Dictionary<string, string> { ["ship_no"] = "單號", ["ship_date"] = "日期", ["over_items"] = "庫存不夠" },
                        Highlights: [new("ship_date", "lt", Today: true), new("over_items", "gt", 0)], Empty: "今天沒有要出的貨"),
                    new("shipments", "detail", "撿貨單", Size: "wide", Follow: "todo", Summary: true,
                        Columns: ["customer_id", "customer_phone", "customer_address", "ship_date", "ship_no"],
                        Labels: new Dictionary<string, string> { ["customer_address"] = "地址", ["ship_no"] = "單號" },
                        Actions: [new("標為已出貨", "status", "shipped")]),
                    new("shipments", "list", "今天已出貨", Filters: [new("ship_date", "eq", "today"), new("status", "eq", "shipped")], Size: "small",
                        Sorts: [new("ship_no")], Columns: ["ship_no", "customer_id"], Labels: new Dictionary<string, string> { ["ship_no"] = "單號" }),
                    new("lines", "list", "品項", Size: "wide", Key: "items", Follow: "todo", FollowField: "shipment_id",
                        Columns: ["product_id", "quantity", "note"], Linked: [new("product_id", "on_hand"), new("product_id", "pending_total")],
                        Labels: new Dictionary<string, string> { ["product_id/on_hand"] = "庫存", ["product_id/pending_total"] = "所有未出的單共要" },
                        Highlights: [new("quantity", "gt", Compare: "product_id/on_hand")]),
                ]),
                // 業務第一眼：收件匣有什麼要確認、哪些單缺貨或延遲（要先跟客戶說）。訂單進度缺貨的排前面，再依出貨日期（延遲的在前）。
                new("業務頁", ["業務"],
                [
                    new("", "kpi", "收件匣待確認", Size: "quarter", Source: "inbox", Alert: true, Unit: "則訊息待確認"),
                    new("shipments", "kpi", "未出貨訂單", Filters: [new("status", "eq", "pending")], Size: "quarter", Unit: "張還沒出貨"),
                    new("shipments", "kpi", "缺貨要跟客戶說", Filters: [new("status", "eq", "pending"), new("short_items", "gt", 0)], Size: "quarter", Alert: true, Unit: "張單有商品庫存不夠出"),
                    new("shipments", "kpi", "延遲", Filters: [new("status", "eq", "pending"), new("ship_date", "lt", "today")], Size: "quarter", Alert: true, Unit: "張過了出貨日"),
                    new("shipments", "list", "訂單進度", Filters: [new("status", "eq", "pending")], Size: "wide", Key: "orders",
                        Sorts: [new("short_items", "desc"), new("ship_date")], Columns: ["ship_no", "customer_id", "ship_date", "item_count", "short_items"],
                        Labels: new Dictionary<string, string> { ["ship_no"] = "單號", ["ship_date"] = "出貨日", ["item_count"] = "品項", ["short_items"] = "不夠出" },
                        Highlights: [new("short_items", "gt", 0), new("ship_date", "lt", Today: true)], Empty: "沒有未出貨的訂單"),
                    new("lines", "list", "這張單的品項", Size: "small", Follow: "orders", FollowField: "shipment_id",
                        Columns: ["product_id", "quantity"], Linked: [new("product_id", "available")],
                        Labels: new Dictionary<string, string> { ["product_id/available"] = "可出貨" },
                        Highlights: [new("product_id/available", "lt", 0)]),
                    new("products", "list", "查可出貨", Size: "large", Sorts: [new("available"), new("product_name")],
                        Columns: ["product_name", "available", "on_hand", "pending_total", "on_order"],
                        Labels: new Dictionary<string, string> { ["product_name"] = "商品", ["pending_total"] = "已訂未出", ["on_order"] = "已叫未到" },
                        Highlights: [new("available", "lt", 0)]),
                ]),
                // 老闆第一眼：本月賣多少、什麼在等我、哪裡出問題（2026-12-01）：四張卡 → 近 6 個月出貨金額（依月份）→ 三種異常並排。
                // 待我核准等流程與簽核做好後再加（第三批第 15 項）。
                new("老闆頁", ["老闆"],
                [
                    new("shipments", "kpi", "本月出貨金額", "sum", "amount", Filters: [new("status", "eq", "shipped"), new("ship_date", "gte", "monthStart")], Size: "quarter", Unit: "元（本月已出貨）"),
                    // 待我核准（2026-12-01）：送審中的請購單。收件匣待確認留在業務頁（業務處理客戶訊息，老闆核准請購）。
                    new("requests", "kpi", "待我核准", Size: "quarter", Alert: true, Unit: "張請購單等你核准", Approval: ["pending"]),
                    new("shipments", "kpi", "延遲出貨", Filters: [new("status", "eq", "pending"), new("ship_date", "lt", "today")], Size: "quarter", Alert: true, Unit: "張過了出貨日"),
                    new("products", "kpi", "缺貨品項", Filters: [new("available", "lt", 0)], Size: "quarter", Alert: true, Unit: "項庫存不夠出（訂的比庫存多）"),
                    new("shipments", "bar", "近 6 個月出貨金額（不含本月）", "sum", "amount", "ship_date",
                        Filters: [new("status", "eq", "shipped"), new("ship_date", "gte", "monthStart-6"), new("ship_date", "lt", "monthStart")],
                        Size: "large", GroupBy: "month"),
                    new("shipments", "list", "庫存不夠出的單", Filters: [new("status", "eq", "pending"), new("short_items", "gt", 0)], Size: "small",
                        Sorts: [new("ship_date"), new("ship_no")], Columns: ["ship_no", "customer_id", "short_items"],
                        Labels: new Dictionary<string, string> { ["ship_no"] = "單號", ["short_items"] = "不夠出" },
                        Highlights: [new("short_items", "gt", 0)], Empty: "沒有庫存不夠出的單", Limit: 5),
                    new("shipments", "list", "延遲出貨", Filters: [new("status", "eq", "pending"), new("ship_date", "lt", "today")], Size: "small",
                        Sorts: [new("ship_date")], Columns: ["ship_no", "customer_id", "ship_date"],
                        Labels: new Dictionary<string, string> { ["ship_no"] = "單號", ["ship_date"] = "出貨日" },
                        Highlights: [new("ship_date", "lt", Today: true)], Empty: "沒有延遲的單", Limit: 5),
                    new("purchases", "list", "逾期未到的進貨", Filters: [new("status", "eq", "pending"), new("expected_date", "lt", "today")], Size: "small",
                        Sorts: [new("expected_date")], Columns: ["po_no", "supplier_id", "expected_date"],
                        Labels: new Dictionary<string, string> { ["po_no"] = "單號", ["expected_date"] = "預計到貨" },
                        Highlights: [new("expected_date", "lt", Today: true)], Empty: "沒有逾期未到的進貨", Limit: 5),
                ]),
            ],
            Inbox: new("customers", "name",
                "shipments", "customer_id", "ship_no", "ship_date", "status", "pending", "cancelled",
                "lines", "shipment_id", "product_id", "quantity", "note",
                "products", "product_name", "aliases", "available",
                InventoryHistory.Messages),
            // 會實際執行的規則（第三批第 15 項）：標為已出貨時出貨日期改成今天，逾期的單出貨後也算進「今天已出」。
            Rules:
            [
                new("shipments", "出貨時填上出貨日期", "update", "status", [new("status", "eq", "shipped")], [new("ship_date", Today: true)]),
                // 老闆核准請購：請購單改成已下單，建立進貨單（待到貨）與一行明細（商品、數量），並給倉管一筆「請準備收貨」。
                // 進貨單號先填「請購轉入」：平台還沒有自動編號，採購拿到供應商單號再改。
                new("requests", "核准後建立進貨單並通知倉管", "approve", Actions: [new("status", "ordered")], Creates:
                [
                    new("purchases", [new("po_no", "value", "請購轉入"), new("po_date", "today"), new("supplier_id", "field", From: "supplier_id"), new("status", "value", "pending")]),
                    new("purchase_lines", [new("purchase_id", "created"), new("product_id", "field", From: "product_id"), new("quantity", "field", From: "quantity")]),
                    new("todos", [new("task", "value", "請準備收貨"), new("product_id", "field", From: "product_id"), new("quantity", "field", From: "quantity"),
                        new("assignee", "value", "倉管"), new("created_on", "today"), new("status", "value", "open")]),
                ]),
            ]);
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

            // 更早的 60 天出貨（獨立的亂數，2026-12-01）：不管哪一天套用，「近 6 個月」都是完整的月份。
            // 期初庫存加上這段出貨量，所以今天的庫存與近 90 天的數字和以前一樣。
            const int Earlier = 60;
            var early = new Lcg(20261201);
            var openingExtra = products.ToDictionary(product => product.Ref, _ => 0);
            var earlyLines = new List<(int Day, string Product, int Qty)>();
            for (var day = 1 - Days - Earlier; day <= -Days; day++)
            {
                foreach (var product in products)
                {
                    if (early.Next() < product.Freq)
                    {
                        var qty = early.Between(product.QtyMin, product.QtyMax);
                        earlyLines.Add((day, product.Ref, qty));
                        openingExtra[product.Ref] += qty;
                    }
                }
            }

            // 專案訂單（辦公椅，另外進貨、當週出完）：亂數讓某幾週出貨特別少時補上，月報表才不會出現假的業績崩跌。
            // 只動辦公椅自己，不影響其他商品的庫存與統計。
            const int ChairPrice = 3200;
            int PriceOf(string product) => product == "chair" ? ChairPrice : product == "b4" ? 780 : products.Single(item => item.Ref == product).Price;
            var span = Days + Earlier;
            var weekly = earlyLines.Concat(shipLines).GroupBy(line => (line.Day + span - 1) / 7)
                .ToDictionary(group => group.Key, group => group.Sum(line => line.Qty * PriceOf(line.Product)));
            var weeks = (span + 6) / 7;
            var average = weekly.Values.Sum() / (decimal)weeks;
            var projects = new List<(int Day, int Qty)>();
            for (var week = 0; week < weeks; week++)
            {
                var day = week * 7 - (span - 1) + 3;
                var deficit = average - weekly.GetValueOrDefault(week);
                if (day > -3 || deficit <= 0) continue;
                var qty = (int)Math.Ceiling(deficit / ChairPrice);
                projects.Add((day, qty));
                orders.Add((day - 13, day - 3, "office", "chair", qty));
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
                ("opening_stock", product.Opening + openingExtra[product.Ref]), ("safety_days", 7), ("max_stock", product.ReorderLevel + product.OrderQty))));
            rows.Add(Row("products", "chair", ("product_name", "辦公椅"), ("aliases", "椅子"), ("unit_price", ChairPrice),
                ("main_supplier", Ref("suppliers", "office")), ("opening_stock", 30), ("safety_days", 7), ("max_stock", 40)));
            // B4 影印紙不在模擬歷史裡（沒有出貨紀錄，列在資料不足）；和 A4 一樣常被叫「白紙」，用來示範收件匣的歧義。
            rows.Add(Row("products", "b4", ("product_name", "B4 影印紙（箱）"), ("aliases", "白紙、影印紙、B4"), ("unit_price", 780),
                ("main_supplier", Ref("suppliers", "paper_co")), ("opening_stock", 30), ("safety_days", 7), ("max_stock", 40)));
            rows.AddRange(customers.Select(customer => Row("customers", customer.Ref,
                ("name", customer.Name), ("phone", customer.Phone), ("address", customer.Address))));

            // 出貨：同一天的品項開成一張單（品項多時分兩張），客戶輪流。
            var shipmentNo = 0;
            int Price(string product) => PriceOf(product);
            void Shipment(int day, string status, params (string Product, int Qty)[] items)
            {
                var id = $"s{++shipmentNo}";
                rows.Add(Row("shipments", id, ("ship_no", $"SH-{shipmentNo:0000}"), ("ship_date", new TemplateDays(day)),
                    ("customer_id", Ref("customers", customers[shipmentNo % customers.Length].Ref)), ("status", status)));
                rows.AddRange(items.Select(item => Row("lines", null,
                    ("shipment_id", Ref("shipments", id)), ("product_id", Ref("products", item.Product)), ("quantity", item.Qty), ("unit_price", Price(item.Product)))));
            }

            foreach (var group in earlyLines.Concat(shipLines).GroupBy(line => line.Day).OrderBy(group => group.Key))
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
                    ("shipment_id", Ref("shipments", id)), ("product_id", Ref("products", item.Product)), ("quantity", item.Qty), ("unit_price", Price(item.Product)))));
            }

            Order(2, "studio", ("pen", 10), ("paper", 2), ("folder", 20));
            Order(3, "school", ("b4", 5), ("marker", 3));
            Order(4, "cafe", ("sticky", 6));

            foreach (var (day, qty) in projects) Shipment(day, "shipped", ("chair", qty));

            // 進貨：同一天向同一家供應商下的單合成一張；日期是到貨日（還沒到的是預計到貨，狀態待到貨）。
            var purchaseNo = 0;
            var typoDone = false;
            foreach (var group in orders.GroupBy(order => (order.Day, order.Arrive, order.Supplier)).OrderBy(group => group.Key.Day))
            {
                var id = $"p{++purchaseNo}";
                var arrived = group.Key.Arrive <= 0;
                rows.Add(Row("purchases", id, ("po_no", $"PO-{purchaseNo:000}"), ("po_date", new TemplateDays(group.Key.Arrive)),
                    ("expected_date", new TemplateDays(group.Key.Arrive)),
                    ("supplier_id", Ref("suppliers", group.Key.Supplier)), ("status", arrived ? "received" : "pending")));
                foreach (var order in group)
                {
                    var cost = (int)Math.Round(PriceOf(order.Product) * 0.6);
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

            // 倉管頁示範：今天要到一張（便利貼）、逾期 3 天還沒到一張（碳粉匣，供應商電話列在逾期未到）。下單日＝預計到貨日往前推交期。
            void Pending(int expected, string supplier, string product, int qty)
            {
                var id = $"p{++purchaseNo}";
                var lead = suppliers.Single(item => item.Ref == supplier).Lead;
                rows.Add(Row("purchases", id, ("po_no", $"PO-{purchaseNo:000}"), ("po_date", new TemplateDays(expected - lead)),
                    ("expected_date", new TemplateDays(expected)), ("supplier_id", Ref("suppliers", supplier)), ("status", "pending")));
                rows.Add(Row("purchase_lines", null, ("purchase_id", Ref("purchases", id)), ("product_id", Ref("products", product)), ("quantity", qty),
                    ("unit_cost", (int)Math.Round(products.Single(item => item.Ref == product).Price * 0.6))));
            }

            Pending(0, "stationery", "sticky", 30);
            Pending(-3, "office", "toner", 8);

            return rows;
        }
    }
}
