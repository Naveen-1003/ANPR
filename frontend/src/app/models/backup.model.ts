export interface BackupTableResult {
  table: string;
  imported: number;
  skipped: number;
}

/** Result of POST /backup/import. */
export interface BackupImportResult {
  tables: BackupTableResult[];
  totalImported: number;
  totalSkipped: number;
}
