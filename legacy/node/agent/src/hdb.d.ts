declare module 'hdb' {
  interface ClientOptions {
    host: string;
    port: number;
    user: string;
    password: string;
    dbName?: string;
  }

  interface Client {
    connect(cb: (err: Error | null) => void): void;
    exec(sql: string, cb: (err: Error | null, result: any) => void): void;
    prepare(sql: string, cb: (err: Error | null, stmt: Statement) => void): void;
    end(): void;
    destroy(): void;
    on(event: string, handler: (...args: any[]) => void): this;
  }

  interface Statement {
    exec(params: unknown, cb: (err: Error | null, result: any) => void): void;
    drop(cb?: (err?: Error) => void): void;
  }

  const _exports: { createClient(options: ClientOptions): Client };
  export = _exports;
}
