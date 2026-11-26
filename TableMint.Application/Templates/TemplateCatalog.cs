using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using static TableMint.Application.Templates.TemplateField;

namespace TableMint.Application.Templates;

/// <summary>內建應用範本。範例資料均為虛構、去識別化內容。</summary>
public static class TemplateCatalog
{
    public static IReadOnlyList<AppTemplate> All { get; } = [Inventory(), Orders(), Repairs(), Events()];

    public static AppTemplate? Find(string key) => All.SingleOrDefault(template => template.Key == key);

    private static AddFieldRequest Text(string key, string label, bool required = false, int max = 100, TextFormat format = TextFormat.Plain) =>
        AddFieldRequest.Text(key, label, required, 1, maxLength: max, format: format);
    private static AddFieldRequest Int(string key, string label, bool required = false, decimal? min = 0) =>
        AddFieldRequest.Number(key, label, required, 1, NumberMode.Integer, min: min);
    private static AddFieldRequest Day(string key, string label, bool required = false) =>
        AddFieldRequest.Date(key, label, required, 1);
    private static AddFieldRequest Select(string key, string label, bool required, params (string Value, string Label)[] options) =>
        AddFieldRequest.SingleSelect(key, label, required, 1, options.Select(option => new SelectOption(option.Value, option.Label, true)).ToArray());
    private static TemplateRow Row(string table, string? id, params (string Key, object? Value)[] data) =>
        new(table, id, data.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
    private static TemplateRef Ref(string table, string row) => new(table, row);

    private static TemplateDays Days(int fromToday) => new(fromToday);

    /// <summary>
    /// 進銷存：商品（現有、最低、最高庫存）、客戶、出貨單與出貨明細，並建好倉管、出貨兩個職務與三個頁面。
    /// 「需要補貨」就是一般的計算欄（缺口＝最低－現有）加篩選，程式裡沒有寫死補貨規則。
    /// 出貨日期以套用當天往回推算，所以「今天的出貨單」一套用就有資料。
    /// </summary>
    private static AppTemplate Inventory() => new(
        "inventory",
        "進銷存",
        "商品庫存、客戶、出貨單與明細；附倉管、出貨兩個職務，以及總覽、倉管頁、出貨頁。",
        "shipments",
        [
            new("products", "商品",
            [
                Of(Text("product_name", "商品名稱", true)),
                Of(Int("unit_price", "單價 (NT$)")),
                Of(Int("on_hand", "現有庫存", true)),
                Of(Int("min_stock", "最低庫存", true)),
                Of(Int("max_stock", "最高庫存", true)),
                Formula("shortage", "缺口", "{min_stock} - {on_hand}"),
                Formula("suggested", "建議訂購", "{max_stock} - {on_hand}"),
                Formula("suggested_amount", "建議訂購金額 (NT$)", "{suggested} * {unit_price}"),
            ],
            // 明細只放倉管要看的重點，其他收在預設收合的「其他」群組（同「調整版面」）。
            ["product_name", "on_hand", "min_stock", "max_stock", "suggested", "unit_price", "#- 其他", "shortage", "suggested_amount"]),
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
                Of(Select("status", "狀態", true, ("pending", "待出貨"), ("shipped", "已出貨"))),
                Rollup("item_count", "品項數", "lines", "shipment_id", "shipment_id"),
            ]),
            new("lines", "出貨明細",
            [
                Link("shipment_id", "所屬出貨單", "shipments", detail: true),
                Link("product_id", "商品", "products"),
                Lookup("product_name", "商品名稱", "product_id", "product_name"),
                Lookup("product_on_hand", "現有庫存", "product_id", "on_hand"),
                Of(Int("quantity", "數量", true, 1)),
            ]),
        ],
        [
            new("products", "需要補貨", [new("shortage", "gt", 0)], [new("shortage", "desc")]),
            new("shipments", "今天的出貨單", [new("ship_date", "eq", "today")], [new("ship_no")]),
        ],
        [
            Row("products", "paper", ("product_name", "A4 影印紙（箱）"), ("unit_price", 650), ("on_hand", 3), ("min_stock", 10), ("max_stock", 40)),
            Row("products", "toner", ("product_name", "碳粉匣"), ("unit_price", 2200), ("on_hand", 2), ("min_stock", 5), ("max_stock", 15)),
            Row("products", "stapler", ("product_name", "釘書機"), ("unit_price", 160), ("on_hand", 6), ("min_stock", 8), ("max_stock", 20)),
            Row("products", "pen", ("product_name", "原子筆（盒）"), ("unit_price", 180), ("on_hand", 30), ("min_stock", 10), ("max_stock", 50)),
            Row("products", "folder", ("product_name", "資料夾"), ("unit_price", 25), ("on_hand", 120), ("min_stock", 50), ("max_stock", 200)),
            Row("products", "sticky", ("product_name", "便利貼"), ("unit_price", 45), ("on_hand", 80), ("min_stock", 30), ("max_stock", 100)),
            Row("customers", "studio", ("name", "晨光設計工作室"), ("phone", "0227001234"), ("address", "台北市信義區示範路 10 號")),
            Row("customers", "cafe", ("name", "綠野咖啡"), ("phone", "0422001234"), ("address", "台中市西區範例街 5 號")),
            Row("customers", "clinic", ("name", "安心牙醫診所"), ("phone", "0722001234"), ("address", "高雄市前鎮區測試路 88 號")),
            Row("shipments", "s1", ("ship_no", "SH-001"), ("ship_date", Days(0)), ("customer_id", Ref("customers", "studio")), ("status", "pending")),
            Row("shipments", "s2", ("ship_no", "SH-002"), ("ship_date", Days(0)), ("customer_id", Ref("customers", "cafe")), ("status", "pending")),
            Row("shipments", "s3", ("ship_no", "SH-003"), ("ship_date", Days(0)), ("customer_id", Ref("customers", "clinic")), ("status", "shipped")),
            Row("shipments", "s4", ("ship_no", "SH-004"), ("ship_date", Days(-1)), ("customer_id", Ref("customers", "studio")), ("status", "shipped")),
            Row("shipments", "s5", ("ship_no", "SH-005"), ("ship_date", Days(1)), ("customer_id", Ref("customers", "clinic")), ("status", "pending")),
            Row("shipments", "s6", ("ship_no", "SH-006"), ("ship_date", Days(-2)), ("customer_id", Ref("customers", "cafe")), ("status", "pending")),
            Row("lines", null, ("shipment_id", Ref("shipments", "s1")), ("product_id", Ref("products", "paper")), ("quantity", 2)),
            Row("lines", null, ("shipment_id", Ref("shipments", "s1")), ("product_id", Ref("products", "pen")), ("quantity", 3)),
            Row("lines", null, ("shipment_id", Ref("shipments", "s2")), ("product_id", Ref("products", "sticky")), ("quantity", 10)),
            Row("lines", null, ("shipment_id", Ref("shipments", "s3")), ("product_id", Ref("products", "toner")), ("quantity", 1)),
            Row("lines", null, ("shipment_id", Ref("shipments", "s3")), ("product_id", Ref("products", "folder")), ("quantity", 20)),
            Row("lines", null, ("shipment_id", Ref("shipments", "s4")), ("product_id", Ref("products", "stapler")), ("quantity", 2)),
            Row("lines", null, ("shipment_id", Ref("shipments", "s5")), ("product_id", Ref("products", "paper")), ("quantity", 1)),
            Row("lines", null, ("shipment_id", Ref("shipments", "s6")), ("product_id", Ref("products", "stapler")), ("quantity", 3)),
        ],
        Roles: ["倉管", "出貨"],
        Pages:
        [
            new("總覽", null,
            [
                new("shipments", "kpi", "今天待出貨", Filters: [new("ship_date", "eq", "today"), new("status", "eq", "pending")]),
                new("products", "kpi", "需要補貨品項", Filters: [new("shortage", "gt", 0)], Alert: true),
                new("shipments", "kpi", "逾期未出貨", Filters: [new("ship_date", "lt", "today"), new("status", "eq", "pending")], Alert: true),
                new("shipments", "list", "今天的出貨單", Filters: [new("ship_date", "eq", "today")], Size: "large",
                    Sorts: [new("ship_no")], Columns: ["ship_no", "customer_id", "status", "item_count"]),
            ]),
            new("倉管頁", ["倉管"],
            [
                new("products", "kpi", "需要補貨品項", Filters: [new("shortage", "gt", 0)], Size: "medium", Alert: true),
                new("products", "kpi", "建議訂購金額", "sum", "suggested_amount", Filters: [new("shortage", "gt", 0)], Size: "medium"),
                new("products", "list", "需要補貨", Filters: [new("shortage", "gt", 0)], Size: "wide", Key: "restock",
                    Sorts: [new("shortage", "desc")], Columns: ["product_name", "on_hand", "min_stock", "max_stock", "shortage", "suggested"]),
                new("products", "detail", "商品明細", Size: "small", Follow: "restock"),
            ]),
            new("出貨頁", ["出貨"],
            [
                new("shipments", "list", "今天的出貨單", Filters: [new("ship_date", "eq", "today")], Size: "medium", Key: "today",
                    Sorts: [new("ship_no")], Columns: ["ship_no", "customer_id", "status", "item_count"]),
                // 第一列：選出貨單、看它的品項與庫存（庫存從商品表帶來，出貨明細不必為了顯示加帶入欄）。
                new("lines", "list", "出貨品項", Size: "medium", Key: "items", Follow: "today", FollowField: "shipment_id",
                    Columns: ["product_id", "quantity"], Linked: [new("product_id", "on_hand"), new("product_id", "min_stock")]),
                // 第二列：改出貨單（例如改成已出貨）；點一個品項，右邊是那個商品。
                new("shipments", "detail", "出貨單明細", Size: "wide", Follow: "today"),
                new("products", "detail", "商品庫存", Size: "small", Follow: "items", FollowField: "product_id"),
            ]),
        ]);

    /// <summary>沿用原「訂單範例」的表名與 FieldKey，舊 API 與既有資料不受影響。</summary>
    private static AppTemplate Orders() => new(
        "orders",
        "訂單管理",
        "客戶、商品、訂單與明細；明細自動帶入單價並計算小計，訂單自動加總金額。",
        "orders",
        [
            new("customers", "客戶名單",
            [
                Of(Text("name", "姓名", true)),
                Of(Text("phone", "電話", true, 30)),
                Of(Select("gender", "性別", false, ("male", "男"), ("female", "女"))),
                Of(Text("city", "常用縣市", max: 50)),
            ]),
            new("products", "商品目錄",
            [
                Of(Text("product_name", "商品名稱", true)),
                Of(Select("category", "商品類別", true, ("audio", "音訊設備"), ("cable", "行動配件"), ("3c", "3C配件"), ("office", "辦公用品"))),
                Of(Int("unit_price", "標準單價 (NT$)", true)),
            ]),
            new("orders", "訂單主檔",
            [
                Of(Text("order_no", "訂單編號", true, 40)),
                Of(Day("order_date", "訂購日期", true)),
                Link("customer_id", "客戶", "customers"),
                Lookup("customer_name", "客戶姓名", "customer_id", "name"),
                Lookup("customer_phone", "客戶電話", "customer_id", "phone"),
                Of(Text("shipping_city", "配送縣市", max: 50)),
                Of(Select("payment_method", "付款方式", true, ("transfer", "轉帳"), ("cod", "貨到付款"), ("linepay", "LINE Pay"))),
                Of(Select("status", "訂單狀態", true, ("pending", "待付款"), ("shipped", "已出貨"), ("done", "已完成"))),
                Rollup("total_amount", "訂單總金額 (NT$)", "lines", "order_id", "subtotal"),
            ]),
            new("lines", "訂單明細",
            [
                Link("order_id", "所屬訂單", "orders", detail: true),
                Link("product_id", "商品", "products"),
                Lookup("product_name", "商品名稱", "product_id", "product_name"),
                Lookup("product_category", "商品類別", "product_id", "category"),
                Lookup("unit_price", "標準單價 (NT$)", "product_id", "unit_price"),
                Of(Int("quantity", "數量", true, 1)),
                Formula("subtotal", "小計 (NT$)", "{quantity} * {unit_price}"),
            ]),
        ],
        [
            new("orders", "待付款訂單", [new("status", "eq", "pending")], [new("order_date")]),
        ],
        [
            Row("customers", "c1", ("name", "溫立誠"), ("phone", "0928033939"), ("gender", "male"), ("city", "桃園市")),
            Row("customers", "c2", ("name", "阿成"), ("phone", "0912345678"), ("gender", "male"), ("city", "台南市")),
            Row("customers", "c3", ("name", "莊雅雯"), ("phone", "0933111222"), ("gender", "female"), ("city", "台南市")),
            Row("customers", "c4", ("name", "何思妤"), ("phone", "0955666777"), ("gender", "female"), ("city", "台北市")),
            Row("products", "earbuds", ("product_name", "藍牙耳機"), ("category", "audio"), ("unit_price", 2490)),
            Row("products", "cable", ("product_name", "充電線"), ("category", "cable"), ("unit_price", 199)),
            Row("products", "webcam", ("product_name", "網路攝影機"), ("category", "3c"), ("unit_price", 1590)),
            Row("products", "mic", ("product_name", "桌上型麥克風"), ("category", "audio"), ("unit_price", 2190)),
            Row("products", "stand", ("product_name", "筆記型電腦支架"), ("category", "office"), ("unit_price", 450)),
            Row("orders", "o100", ("order_no", "ORD20260100"), ("order_date", "2026-01-15"), ("customer_id", Ref("customers", "c1")), ("shipping_city", "桃園市"), ("payment_method", "transfer"), ("status", "pending")),
            Row("orders", "o099", ("order_no", "ORD20260099"), ("order_date", "2026-01-12"), ("customer_id", Ref("customers", "c2")), ("shipping_city", "台南市"), ("payment_method", "cod"), ("status", "shipped")),
            Row("orders", "o098", ("order_no", "ORD20260098"), ("order_date", "2026-01-08"), ("customer_id", Ref("customers", "c3")), ("shipping_city", "台南市"), ("payment_method", "linepay"), ("status", "done")),
            Row("orders", "o097", ("order_no", "ORD20260097"), ("order_date", "2026-01-20"), ("customer_id", Ref("customers", "c4")), ("shipping_city", "台北市"), ("payment_method", "transfer"), ("status", "pending")),
            Row("lines", null, ("order_id", Ref("orders", "o100")), ("product_id", Ref("products", "cable")), ("quantity", 1)),
            Row("lines", null, ("order_id", Ref("orders", "o100")), ("product_id", Ref("products", "earbuds")), ("quantity", 1)),
            Row("lines", null, ("order_id", Ref("orders", "o099")), ("product_id", Ref("products", "earbuds")), ("quantity", 1)),
            Row("lines", null, ("order_id", Ref("orders", "o099")), ("product_id", Ref("products", "webcam")), ("quantity", 1)),
            Row("lines", null, ("order_id", Ref("orders", "o099")), ("product_id", Ref("products", "stand")), ("quantity", 1)),
            Row("lines", null, ("order_id", Ref("orders", "o098")), ("product_id", Ref("products", "mic")), ("quantity", 1)),
            Row("lines", null, ("order_id", Ref("orders", "o098")), ("product_id", Ref("products", "cable")), ("quantity", 2)),
            Row("lines", null, ("order_id", Ref("orders", "o097")), ("product_id", Ref("products", "webcam")), ("quantity", 1)),
            Row("lines", null, ("order_id", Ref("orders", "o097")), ("product_id", Ref("products", "stand")), ("quantity", 2)),
        ],
        [
            new("orders", "kpi", "待付款訂單", "count", Filters: [new("status", "eq", "pending")]),
            new("orders", "kpi", "訂單金額合計", "sum", "total_amount"),
            new("orders", "bar", "各客戶的訂單金額", "sum", "total_amount", "customer_id", Size: "medium"),
        ]);

    private static AppTemplate Repairs() => new(
        "repairs",
        "維修工單",
        "報修客戶、設備、工單與維修項目；項目計算小計，工單自動加總維修費用並列出未完修工單。",
        "tickets",
        [
            new("customers", "報修客戶",
            [
                Of(Text("name", "客戶名稱", true)),
                Of(Text("phone", "聯絡電話", true, 30)),
                Of(Text("address", "地址", max: 200)),
            ]),
            new("equipment", "設備清單",
            [
                Of(Text("serial_no", "設備序號", true, 50)),
                Of(Text("model", "型號", true)),
                Link("customer_id", "所屬客戶", "customers"),
                Lookup("customer_name", "客戶名稱", "customer_id", "name"),
                Of(Day("warranty_until", "保固到期日")),
            ]),
            new("tickets", "維修工單",
            [
                Of(Text("ticket_no", "工單編號", true, 40)),
                Of(Day("reported_on", "報修日期", true)),
                Link("customer_id", "報修客戶", "customers"),
                Lookup("customer_phone", "聯絡電話", "customer_id", "phone"),
                Link("equipment_id", "設備", "equipment"),
                Lookup("equipment_model", "型號", "equipment_id", "model"),
                Of(Text("issue", "故障描述", true, 500)),
                Of(Select("priority", "優先順序", true, ("high", "高"), ("normal", "中"), ("low", "低"))),
                Of(Select("technician", "負責技師", false, ("wang", "王師傅"), ("lee", "李師傅"), ("chen", "陳師傅"))),
                Of(Select("status", "狀態", true, ("new", "待派工"), ("repairing", "維修中"), ("ready", "待取件"), ("done", "已完修"))),
                Rollup("total_cost", "維修費用 (NT$)", "items", "ticket_id", "subtotal"),
            ]),
            new("items", "維修項目",
            [
                Link("ticket_id", "所屬工單", "tickets", detail: true),
                Of(Text("item", "項目", true)),
                Of(Select("kind", "類別", true, ("labor", "工資"), ("part", "零件"))),
                Of(Int("quantity", "數量", true, 1)),
                Of(Int("unit_price", "單價 (NT$)", true)),
                Formula("subtotal", "小計 (NT$)", "{quantity} * {unit_price}"),
            ]),
        ],
        [
            new("tickets", "未完修工單", [new("status", "ne", "done")], [new("reported_on")]),
            new("tickets", "高優先待處理", [new("priority", "eq", "high"), new("status", "ne", "done")], [new("reported_on")]),
        ],
        [
            Row("customers", "lin", ("name", "林記餐飲"), ("phone", "0223456789"), ("address", "台北市中山區示範路 1 號")),
            Row("customers", "sun", ("name", "日光診所"), ("phone", "0422334455"), ("address", "台中市西區範例街 8 號")),
            Row("customers", "chou", ("name", "周先生"), ("phone", "0987654321"), ("address", "高雄市苓雅區測試路 20 號")),
            Row("equipment", "fridge", ("serial_no", "RF-2301"), ("model", "商用冷藏櫃 RC-500"), ("customer_id", Ref("customers", "lin")), ("warranty_until", "2027-03-31")),
            Row("equipment", "oven", ("serial_no", "OV-1180"), ("model", "蒸烤箱 SO-20"), ("customer_id", Ref("customers", "lin")), ("warranty_until", "2026-06-30")),
            Row("equipment", "printer", ("serial_no", "PR-7702"), ("model", "雷射印表機 LP-310"), ("customer_id", Ref("customers", "sun")), ("warranty_until", "2027-12-31")),
            Row("equipment", "aircon", ("serial_no", "AC-0915"), ("model", "分離式冷氣 AC-28"), ("customer_id", Ref("customers", "chou"))),
            Row("tickets", "t1", ("ticket_no", "WO-2026-001"), ("reported_on", "2026-10-28"), ("customer_id", Ref("customers", "lin")), ("equipment_id", Ref("equipment", "fridge")), ("issue", "冷藏溫度降不下來"), ("priority", "high"), ("technician", "wang"), ("status", "repairing")),
            Row("tickets", "t2", ("ticket_no", "WO-2026-002"), ("reported_on", "2026-10-30"), ("customer_id", Ref("customers", "sun")), ("equipment_id", Ref("equipment", "printer")), ("issue", "卡紙並出現異音"), ("priority", "normal"), ("technician", "lee"), ("status", "ready")),
            Row("tickets", "t3", ("ticket_no", "WO-2026-003"), ("reported_on", "2026-11-02"), ("customer_id", Ref("customers", "chou")), ("equipment_id", Ref("equipment", "aircon")), ("issue", "室內機漏水"), ("priority", "high"), ("status", "new")),
            Row("tickets", "t4", ("ticket_no", "WO-2026-004"), ("reported_on", "2026-10-15"), ("customer_id", Ref("customers", "lin")), ("equipment_id", Ref("equipment", "oven")), ("issue", "面板按鍵失靈"), ("priority", "low"), ("technician", "chen"), ("status", "done")),
            Row("items", null, ("ticket_id", Ref("tickets", "t1")), ("item", "到府檢測"), ("kind", "labor"), ("quantity", 1), ("unit_price", 800)),
            Row("items", null, ("ticket_id", Ref("tickets", "t1")), ("item", "壓縮機啟動電容"), ("kind", "part"), ("quantity", 1), ("unit_price", 1200)),
            Row("items", null, ("ticket_id", Ref("tickets", "t2")), ("item", "進紙滾輪"), ("kind", "part"), ("quantity", 2), ("unit_price", 350)),
            Row("items", null, ("ticket_id", Ref("tickets", "t2")), ("item", "維修工資"), ("kind", "labor"), ("quantity", 1), ("unit_price", 600)),
            Row("items", null, ("ticket_id", Ref("tickets", "t4")), ("item", "控制面板"), ("kind", "part"), ("quantity", 1), ("unit_price", 2400)),
            Row("items", null, ("ticket_id", Ref("tickets", "t4")), ("item", "維修工資"), ("kind", "labor"), ("quantity", 1), ("unit_price", 600)),
        ],
        [
            new("tickets", "kpi", "待派工", "count", Filters: [new("status", "eq", "new")]),
            new("tickets", "bar", "各技師未完修工單", "count", Group: "technician", Filters: [new("status", "ne", "done")], Size: "medium"),
            new("tickets", "bar", "各客戶的維修費用", "sum", "total_cost", "customer_id", Size: "medium"),
        ]);

    private static AppTemplate Events() => new(
        "events",
        "活動報名",
        "活動、參加者與報名紀錄；活動自動統計報名人數、剩餘名額與已收金額，並列出未報到與未繳費。",
        "registrations",
        [
            new("events", "活動",
            [
                Of(Text("title", "活動名稱", true)),
                Of(Day("event_date", "活動日期", true)),
                Of(Text("venue", "地點", max: 200)),
                Of(Int("capacity", "名額", true, 1)),
                Of(Int("fee", "報名費 (NT$)", true)),
                Rollup("registered", "報名人數", "registrations", "event_id", "event_id"),
                Formula("remaining", "剩餘名額", "{capacity} - {registered}"),
                Rollup("paid_total", "已收金額 (NT$)", "registrations", "event_id", "paid"),
            ]),
            new("attendees", "參加者",
            [
                Of(Text("name", "姓名", true)),
                Of(Text("phone", "電話", true, 30)),
                Of(Text("email", "Email", max: 200, format: TextFormat.Email)),
                Of(Text("organization", "單位")),
            ]),
            new("registrations", "報名紀錄",
            [
                Of(Text("reg_no", "報名編號", true, 40)),
                Link("event_id", "活動", "events", detail: true),
                Lookup("event_title", "活動名稱", "event_id", "title"),
                Lookup("event_date", "活動日期", "event_id", "event_date"),
                Link("attendee_id", "參加者", "attendees"),
                Lookup("attendee_name", "姓名", "attendee_id", "name"),
                Lookup("attendee_phone", "電話", "attendee_id", "phone"),
                Of(Day("registered_on", "報名日期", true)),
                Of(Int("paid", "繳費金額 (NT$)")),
                Of(Select("payment_status", "繳費狀態", true, ("unpaid", "未繳"), ("paid", "已繳"), ("free", "免費"))),
                Of(Select("check_in", "報到", true, ("no", "未報到"), ("yes", "已報到"))),
            ]),
        ],
        [
            new("registrations", "未報到", [new("check_in", "eq", "no")], [new("registered_on")]),
            new("registrations", "未繳費", [new("payment_status", "eq", "unpaid")], [new("registered_on")]),
            new("events", "名額將滿", Sorts: [new("event_date")], Formats: [new("remaining", "lt", 3)]),
        ],
        [
            Row("events", "workshop", ("title", "資料整理工作坊"), ("event_date", "2026-11-21"), ("venue", "示範大樓 3F 教室"), ("capacity", 20), ("fee", 500)),
            Row("events", "talk", ("title", "無程式碼應用講座"), ("event_date", "2026-12-05"), ("venue", "線上"), ("capacity", 4), ("fee", 0)),
            Row("attendees", "a1", ("name", "陳怡君"), ("phone", "0911000111"), ("email", "yijun@example.com"), ("organization", "示範科技")),
            Row("attendees", "a2", ("name", "黃志豪"), ("phone", "0922000222"), ("email", "zhihao@example.com"), ("organization", "範例大學")),
            Row("attendees", "a3", ("name", "張雅婷"), ("phone", "0933000333"), ("organization", "測試基金會")),
            Row("attendees", "a4", ("name", "李宗翰"), ("phone", "0944000444"), ("email", "zonghan@example.com")),
            Row("registrations", null, ("reg_no", "REG-001"), ("event_id", Ref("events", "workshop")), ("attendee_id", Ref("attendees", "a1")), ("registered_on", "2026-11-01"), ("paid", 500), ("payment_status", "paid"), ("check_in", "no")),
            Row("registrations", null, ("reg_no", "REG-002"), ("event_id", Ref("events", "workshop")), ("attendee_id", Ref("attendees", "a2")), ("registered_on", "2026-11-02"), ("paid", 0), ("payment_status", "unpaid"), ("check_in", "no")),
            Row("registrations", null, ("reg_no", "REG-003"), ("event_id", Ref("events", "workshop")), ("attendee_id", Ref("attendees", "a3")), ("registered_on", "2026-11-03"), ("paid", 500), ("payment_status", "paid"), ("check_in", "no")),
            Row("registrations", null, ("reg_no", "REG-004"), ("event_id", Ref("events", "talk")), ("attendee_id", Ref("attendees", "a1")), ("registered_on", "2026-11-03"), ("paid", 0), ("payment_status", "free"), ("check_in", "yes")),
            Row("registrations", null, ("reg_no", "REG-005"), ("event_id", Ref("events", "talk")), ("attendee_id", Ref("attendees", "a4")), ("registered_on", "2026-11-04"), ("paid", 0), ("payment_status", "free"), ("check_in", "no")),
        ],
        [
            new("registrations", "kpi", "未繳費", "count", Filters: [new("payment_status", "eq", "unpaid")]),
            new("events", "kpi", "已收金額合計", "sum", "paid_total"),
            new("events", "bar", "各活動的報名人數", "sum", "registered", "title", Size: "medium"),
        ]);
}
