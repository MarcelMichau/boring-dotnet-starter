import { Auth0Context, useAuth0 } from "@auth0/auth0-react";
import { type ReactNode, useState } from "react";

type Session = { token: string; sub: string; name: string; email: string };

declare global {
	interface Window {
		__surveyFitSession?: Session;
	}
}

// Playwright injects this short-lived test session in Vite dev mode only.
export function SpikeIdentity({ session, children }: { session: Session; children: ReactNode }) {
	const defaults = useAuth0();
	const [signedIn, setSignedIn] = useState(true);
	const [user] = useState({ sub: session.sub, name: session.name, email: session.email });

	const context = {
		...defaults,
		user: signedIn ? user : undefined,
		isAuthenticated: signedIn,
		isLoading: false,
		getAccessTokenSilently: (async () => session.token) as typeof defaults.getAccessTokenSilently,
		loginWithRedirect: async () => setSignedIn(true),
		logout: async () => setSignedIn(false),
	};

	return <Auth0Context.Provider value={context}>{children}</Auth0Context.Provider>;
}
