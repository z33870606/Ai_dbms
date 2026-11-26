// 各測試類別都會對同一個測試資料庫執行 MigrateAsync；並行時第一次建表會互相衝突（42P07）。
[assembly: CollectionBehavior(DisableTestParallelization = true)]
