// Compatibility transport for the pinned FSG client. The React feature hooks retain
// their FSG model and cache behavior. Only this transport speaks the versioned API.
type Profile = { sub?: string; name?: string; email?: string };
type SurveyOption = { optionText: string; preferredNumberOfVotes: number; numberOfVotes: number };
type Survey = {
	id: number;
	surveyTopic: string;
	respondentType: string;
	numberOfRespondents: number;
	createdOn: string;
	surveyOptions: SurveyOption[];
};

const surveys = "/v1/surveys";
const legacySurveys = "/api/survey";
const registrationKeys = new WeakMap<Profile, string>();

function problem(status: number, detail: string) {
	return Response.json({ detail }, { status });
}

function projectSurvey(survey: Survey, profile: Profile | undefined) {
	return {
		id: survey.id,
		topic: survey.surveyTopic,
		respondentType: survey.respondentType,
		numberOfRespondents: survey.numberOfRespondents,
		createdOn: survey.createdOn,
		options: survey.surveyOptions,
		// The versioned endpoint already enforced ownership for this request.
		ownerExternalUserId: profile?.sub,
	};
}

function projectSummary(survey: Survey) {
	const winner = survey.surveyOptions.reduce<SurveyOption | undefined>(
		(current, option) => !current || option.numberOfVotes > current.numberOfVotes ? option : current,
		undefined,
	);
	return {
		id: survey.id,
		topic: survey.surveyTopic,
		respondentType: survey.respondentType,
		numberOfRespondents: survey.numberOfRespondents,
		numberOfOptions: survey.surveyOptions.length,
		winningOption: winner?.optionText ?? "",
		winningOptionNumberOfVotes: winner?.numberOfVotes ?? 0,
	};
}

function projectResponse(response: Response, data: unknown) {
	const headers = new Headers(response.headers);
	headers.delete("content-length");
	headers.delete("content-encoding");
	return Response.json(data, { status: response.status, headers });
}

export function starterTransport(profile: Profile | undefined, send = fetch) {
	return async (request: Request): Promise<Response> => {
		const url = new URL(request.url);
		const headers = new Headers(request.headers);
		const call = (path: string, method = request.method, body?: string) =>
			send(new Request(new URL(path, url), { method, headers, body, signal: request.signal }));

		if (url.pathname === "/api/user/register") {
			if (!profile?.sub || !profile.email) {
				return problem(400, "The prototype requires an email in the signed-in profile.");
			}
			let key = registrationKeys.get(profile);
			if (!key) {
				key = crypto.randomUUID();
				registrationKeys.set(profile, key);
			}
			headers.set("Idempotency-Key", key);
			headers.set("Content-Type", "application/json");
			return call(`${surveys}/registration`, "POST", JSON.stringify({
				displayName: profile.name || profile.email,
				emailAddress: profile.email,
			}));
		}

		const path = surveys + url.pathname.slice(legacySurveys.length);
		if (request.method === "POST") {
			headers.set("Idempotency-Key", crypto.randomUUID());
		}

		if (request.method === "DELETE") {
			// Surveys have no update route in this slice. Read the owned resource's
			// current version, then let the API guard the race between GET and DELETE.
			const current = await call(path, "GET");
			if (!current.ok) return current;
			const etag = current.headers.get("ETag");
			if (!etag) return problem(502, "The survey API omitted its version.");
			headers.set("If-Match", etag);
			return call(path);
		}

		const response = await call(path, request.method, request.body ? await request.text() : undefined);
		if (!response.ok) {
			if (response.status === 400 || response.status === 422) {
				const details = await response.clone().json().catch(() => null);
				if (details?.errors) {
					const fields = Object.fromEntries(Object.entries(details.errors).map(([field, messages]) =>
						[field.charAt(0).toLowerCase() + field.slice(1), messages],
					));
					return Response.json(fields, { status: 422 });
				}
			}
			return response;
		}
		if (path === `${surveys}/analyze`) return response;
		if (path === `${surveys}/user`) {
			const list: Survey[] = await response.json();
			return projectResponse(response, list.map(projectSummary));
		}
		const survey: Survey = await response.json();
		return projectResponse(response, projectSurvey(survey, profile));
	};
}
