/** The server answered, but not with success. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
  ) {
    super(message);
  }
}

/** The user has to sign in again. */
export class SignedOutError extends Error {}

/**
 * Keeps the access token and sends requests with it.
 *
 * The access token is only in this object, so it is gone when the page closes and other sites or
 * browser extensions cannot find it in storage. The refresh token is in an HttpOnly cookie: this code
 * cannot read it, the browser adds it by itself to requests under /auth.
 */
export class Session {
  private accessToken: string | null = null;
  private refreshing: Promise<boolean> | null = null;

  constructor(private readonly onSignedOut: () => void) {}

  async signIn(email: string, password: string): Promise<void> {
    const response = await fetch("/auth/login", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ email, password }),
    });
    if (response.status === 401) throw new ApiError(401, "Wrong email or password.");
    await this.keepToken(response);
  }

  async signOut(): Promise<void> {
    await withCookieLock(async () => {
      const response = await fetch("/auth/logout", { method: "POST" });
      if (!response.ok) throw await toError(response);
    });
    this.accessToken = null;
    this.onSignedOut();
  }

  /**
   * Gets a new access token with the refresh cookie. Returns false when the user must sign in.
   *
   * The server accepts each refresh token once, and treats a second use as theft. So several requests
   * that fail together must share one refresh.
   */
  refresh(): Promise<boolean> {
    this.refreshing ??= this.refreshOnce().finally(() => {
      this.refreshing = null;
    });
    return this.refreshing;
  }

  private refreshOnce(): Promise<boolean> {
    return withCookieLock(async () => {
      const response = await fetch("/auth/refresh", { method: "POST" });
      if (response.status === 401) {
        this.accessToken = null;
        return false;
      }
      await this.keepToken(response);
      return true;
    });
  }

  /** Sends a request with the access token. If the token has expired, refreshes it and tries once more. */
  async request<T>(path: string, init: RequestInit = {}): Promise<T> {
    const usedToken = this.accessToken;
    let response = await this.send(path, init);

    if (response.status === 401) {
      // Another request may have refreshed the token while this one was on its way.
      const hasNewToken = this.accessToken !== null && this.accessToken !== usedToken;
      if (hasNewToken || (await this.refresh())) response = await this.send(path, init);

      if (response.status === 401) {
        this.accessToken = null;
        this.onSignedOut();
        throw new SignedOutError("Your session has ended.");
      }
    }

    if (!response.ok) throw await toError(response);
    return (await response.json()) as T;
  }

  private send(path: string, init: RequestInit): Promise<Response> {
    const headers = new Headers(init.headers);
    headers.set("Authorization", `Bearer ${this.accessToken}`);
    return fetch(path, { ...init, headers });
  }

  private async keepToken(response: Response): Promise<void> {
    if (!response.ok) throw await toError(response);
    this.accessToken = ((await response.json()) as { accessToken: string }).accessToken;
  }
}

/** All tabs share one refresh cookie, so only one tab at a time may use it. */
function withCookieLock<T>(work: () => Promise<T>): Promise<T> {
  return navigator.locks.request("refresh-cookie", work) as Promise<T>;
}

/** The services answer errors as ProblemDetails, with a correlation id that finds the request in the logs. */
async function toError(response: Response): Promise<ApiError> {
  const problem = (await response.json().catch(() => ({}))) as { title?: string; correlationId?: string };
  const reference = problem.correlationId ? ` Reference: ${problem.correlationId}` : "";
  const reason = response.status >= 500 ? "The service is not available right now." : (problem.title ?? "The request failed.");
  return new ApiError(response.status, reason + reference);
}

/** A text for the screen. */
export function messageOf(error: unknown): string {
  return error instanceof ApiError || error instanceof SignedOutError
    ? error.message
    : "Cannot reach the server. Check that it is running.";
}
