export interface DbAdapter {
  query(sql: string, params?: unknown[]): Promise<any[]>;
  mutate(sql: string, params?: unknown[]): Promise<{ rowsAffected: number }>;
  close(): Promise<void>;
}
