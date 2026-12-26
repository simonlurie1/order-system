import { createContext, use, useCallback, useEffect, useMemo, useState, type ReactNode } from "react";
import { Session } from "./session";

type Status = "checking" | "unreachable" | "signedOut" | "signedIn";

interface Auth {
  status: Status;
  session: Session;
  signIn: (email: string, password: string) => Promise<void>;
  retry: () => void;
}

const AuthContext = createContext<Auth | null>(null);

/** Knows whether a user is signed in, and shares it with every component below. */
export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<Status>("checking");
  const [session] = useState(() => new Session(() => setStatus("signedOut")));

  // After a page reload the access token is gone, but the refresh cookie can still bring a new one.
  const restore = useCallback(() => {
    session.refresh().then(
      (signedIn) => setStatus(signedIn ? "signedIn" : "signedOut"),
      () => setStatus("unreachable"),
    );
  }, [session]);

  useEffect(restore, [restore]);

  const auth = useMemo<Auth>(
    () => ({
      status,
      session,
      signIn: async (email, password) => {
        await session.signIn(email, password);
        setStatus("signedIn");
      },
      retry: () => {
        setStatus("checking");
        restore();
      },
    }),
    [status, session, restore],
  );

  return <AuthContext value={auth}>{children}</AuthContext>;
}

export function useAuth(): Auth {
  const auth = use(AuthContext);
  if (!auth) throw new Error("useAuth must be used inside AuthProvider.");
  return auth;
}
