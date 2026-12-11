import assert from "node:assert/strict";
import { chromium } from "playwright";
import { createServer } from "vite";

const nativeSql = process.env.FSG_SPIKE_SQL === "1";
const token = process.env.FSG_SPIKE_TOKEN;
const session = {
	token,
	sub: process.env.FSG_SPIKE_SUBJECT,
	name: "Survey Fit",
	email: "survey-fit@example.test",
};
const question = "Which editor should the team use?";
const analysisDraft = {
	surveyTopic: question,
	respondentType: "Developers",
	surveyOptions: [{ optionText: "Vim", preferredNumberOfVotes: 20 }, { optionText: "Emacs" }],
};
const api = async (path, { method = "GET", bearer = token, body } = {}) =>
	fetch(new URL(`/v1/surveys${path}`, process.env.API_HTTP), {
		method,
		headers: {
			Authorization: `Bearer ${bearer}`,
			...(body && { "Content-Type": "application/json", "Idempotency-Key": crypto.randomUUID() }),
		},
		body: body && JSON.stringify(body),
	});

const denied = await api("/analyze", {
	method: "POST", bearer: process.env.FSG_SPIKE_READ_ONLY_TOKEN, body: analysisDraft,
});
assert.equal(denied.status, 403);
const invalid = await api("/analyze", {
	method: "POST", body: { ...analysisDraft, surveyOptions: Array(21).fill(analysisDraft.surveyOptions[0]) },
});
assert.equal(invalid.status, 400);
const unavailable = await api("/analyze", {
	method: "POST", body: { ...analysisDraft, surveyTopic: "Provider unavailable" },
});
assert.equal(unavailable.status, 503);
assert.equal((await unavailable.json()).code, "survey-analysis.request.failed");

const vite = await createServer({ server: { port: 0 } });
try {
	await vite.listen();
	const browser = await chromium.launch();
	try {
		const page = await browser.newPage();
		page.setDefaultTimeout(8_000);
		await page.addInitScript((identity) => { window.__surveyFitSession = identity; }, session);
		const requests = [];
		const stub = { survey: null };
		const tag = '"fixture-version"';
		await page.route("**/v1/surveys**", async (route) => {
			const request = route.request();
			const { pathname } = new URL(request.url());
			const method = request.method();
			const headers = request.headers();
			requests.push({ method, pathname, headers });
			assert.equal(headers.authorization, `Bearer ${token}`);
			if (method === "POST") assert.ok(headers["idempotency-key"]);
			if (nativeSql || pathname.endsWith("/analyze")) return route.continue();
			if (pathname.endsWith("/registration")) {
				assert.deepEqual(request.postDataJSON(), { displayName: session.name, emailAddress: session.email });
				return route.fulfill({ status: 201, json: { id: 1, isNewRegistration: true } });
			}
			if (method === "POST") {
				const draft = request.postDataJSON();
				assert.equal(draft.surveyOptions[0].preferredNumberOfVotes, 20);
				stub.survey = { ...draft, id: 42, createdOn: "2026-12-04T00:00:00Z",
					surveyOptions: [{ optionText: "Vim", preferredNumberOfVotes: 20, numberOfVotes: 20 },
						{ optionText: "Emacs", preferredNumberOfVotes: 0, numberOfVotes: 0 }] };
				return route.fulfill({ status: 201, json: stub.survey, headers: { etag: tag } });
			}
			if (pathname.endsWith("/user")) return route.fulfill({ json: stub.survey ? [stub.survey] : [] });
			if (method === "DELETE") {
				assert.equal(headers["if-match"], tag);
				stub.survey = null;
				return route.fulfill({ status: 204 });
			}
			return stub.survey
				? route.fulfill({ json: stub.survey, headers: { etag: tag } })
				: route.fulfill({ status: 404 });
		});

		await page.goto(vite.resolvedUrls.local[0]);
		await page.getByLabel("Target Audience (Respondent Type)").fill("Developers");
		await page.getByLabel("Question (Survey Topic)").fill(question);
		await page.getByRole("spinbutton", { name: "Number of Respondents" }).fill("30");
		await page.getByRole("textbox", { name: "#1", exact: true }).fill("Vim");
		await page.getByRole("spinbutton", { name: "Preferred Votes for #1" }).fill("20");
		await page.getByRole("button", { name: "Add Option" }).click();
		await page.getByRole("textbox", { name: "#2", exact: true }).fill("Emacs");
		await page.getByRole("button", { name: "Analyse Survey" }).click();
		await page.getByText("Survey Has Already Voted", { exact: true }).waitFor();
		await page.getByText("Rigging Advisory", { exact: true }).waitFor();
		await page.getByRole("checkbox", { name: /confirm that I want/ }).check();
		const created = page.waitForResponse((response) =>
			new URL(response.url()).pathname === "/v1/surveys" && response.request().method() === "POST");
		await page.getByRole("button", { name: /Create Survey \(Despite/ }).click();
		const createdResponse = await created;
		assert.equal(createdResponse.status(), 201);
		const survey = await createdResponse.json();
		assert.equal(survey.numberOfRespondents, 30);
		const votes = Object.fromEntries(survey.surveyOptions.map((option) => [option.optionText, option.numberOfVotes]));
		// FSG's fixed distribution leaves the remaining ten votes unassigned.
		assert.deepEqual(votes, { Vim: 20, Emacs: 0 });

		const detail = page.getByRole("region", { name: "Survey Results" });
		await detail.getByText(question).waitFor();
		const read = page.waitForResponse((response) =>
			new URL(response.url()).pathname === `/v1/surveys/${survey.id}` && response.request().method() === "GET");
		await page.getByRole("button", { name: "Get Survey", exact: true }).click();
		assert.equal((await read).status(), 200);
		await page.getByRole("button", { name: "Get My Surveys" }).click();
		const row = page.getByRole("row", { name: new RegExp(question.replace("?", "\\?")) });
		await row.getByText("Vim", { exact: true }).waitFor();

		if (nativeSql) {
			const other = process.env.FSG_SPIKE_OTHER_TOKEN;
			const registerOther = await api("/registration", {
				method: "POST", bearer: other, body: { displayName: "Other", emailAddress: "other@example.test" },
			});
			assert.equal(registerOther.status, 201);
			assert.equal((await api(`/${survey.id}`, { bearer: other })).status, 404);
			assert.deepEqual(await (await api("/user", { bearer: other })).json(), []);
		}

		await row.getByRole("button", { name: /Delete survey/ }).click();
		const deleted = page.waitForResponse((response) => response.request().method() === "DELETE");
		await page.getByRole("button", { name: "Delete", exact: true }).click();
		assert.equal((await deleted).status(), 204);
		await row.waitFor({ state: "hidden" });
		await detail.waitFor({ state: "hidden" });
		assert.equal(requests[0].pathname, "/v1/surveys/registration");
		const deletion = requests.at(requests.findIndex(({ method }) => method === "DELETE"));
		assert.ok(deletion.headers["if-match"]);
		await page.getByRole("button", { name: "Log out (Survey Fit)" }).click();
		await page.getByRole("button", { name: "Log in / Register" }).waitFor();
		console.log(`React smoke passed using ${nativeSql ? "SQL Server" : "browser CRUD fixtures"} and the real analysis API with a SystemOne fixture.`);
	} finally {
		await browser.close();
	}
} finally {
	await vite.close();
}
