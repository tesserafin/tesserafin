# Database migrations

The schema is the model of `TesserafinDbContext`. `DatabaseMigrator` (in `Tesserafin.Server`) applies the
migrations of this folder when the server starts.

- `Baseline.cs` creates the schema of 0.3.0, the first published version. It has the id of the last migration
  of 0.3.0, so a database of that version already has it.
- Each later change has its own migration.

To add one after a change of the model, from the root of the repository:

```console
$ dotnet tool restore
$ dotnet ef migrations add <Name> --project src/Tesserafin.Database/Tesserafin.Database.Providers.Sqlite --output-dir Migrations
```

Then check that a database of 0.3.0 and a new one end with the same schema: `DatabaseMigratorTests` compares them.
