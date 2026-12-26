import { AuthProvider, useAuth } from "./AuthContext";
import { LoginPage } from "./LoginPage";
import { ShopPage } from "./ShopPage";

export function App() {
  return (
    <AuthProvider>
      <CurrentPage />
    </AuthProvider>
  );
}

function CurrentPage() {
  const { status, retry } = useAuth();

  switch (status) {
    case "checking":
      return <p className="page-message">Loading…</p>;
    case "unreachable":
      return (
        <div className="page-message" role="alert">
          <p>Cannot reach the server. Check that it is running.</p>
          <button onClick={retry}>Try again</button>
        </div>
      );
    case "signedOut":
      return <LoginPage />;
    case "signedIn":
      return <ShopPage />;
  }
}
