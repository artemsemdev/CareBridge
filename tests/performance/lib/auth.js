import http from "k6/http";
import { config } from "./config.js";

/**
 * The two ways CareBridge is called, as the real clients call it (ADR-018):
 *
 * - **A persona through the BFF**: the authorization code flow on Keycloak's own login form, then the BFF's session
 *   cookie and `X-CSRF: 1` on every `/api/...` request. The SPA never sees a token, and neither does k6.
 * - **The device feed**: the client credentials grant of the realm's `carebridge-device-simulator` client, and the
 *   token on monitoring's batch API, which trusts that client besides the BFF (tools/DeviceSimulator/README.md).
 */

const realmUrl = () => `${config.keycloakUrl}/realms/carebridge`;

/**
 * Signs a persona in through `/bff/login` and Keycloak's login form and returns the BFF's cookies, which setup() hands
 * to the VUs: one session per persona, shared by every VU, as one person's browser tabs share it. Each sign-in has a
 * cookie jar of its own, as a separate browser would: with a shared jar, the second persona would find the first one's
 * BFF session (and Keycloak's single sign-on) and be signed in as them.
 */
export function signIn(userName, password) {
  const jar = new http.CookieJar();
  const loginPage = http.get(`${config.baseUrl}/bff/login?returnUrl=%2F`, {
    jar,
    tags: { name: "bff.login" },
  });
  if (
    loginPage.status !== 200 ||
    !loginPage.url.includes("/realms/carebridge/")
  ) {
    throw new Error(
      `GET /bff/login did not lead to Keycloak's login form (status ${loginPage.status}, at ${loginPage.url}).`,
    );
  }

  // The form posts to Keycloak, which redirects to the BFF's callback; the BFF sets its session cookie there.
  loginPage.submitForm({
    formSelector: "#kc-form-login",
    fields: { username: userName, password },
    params: { jar, tags: { name: "keycloak.login" } },
  });

  const cookies = {};
  for (const [name, values] of Object.entries(
    jar.cookiesForURL(config.baseUrl),
  )) {
    cookies[name] = values[0];
  }
  const user = http.get(`${config.baseUrl}/bff/user`, {
    jar,
    headers: { "X-CSRF": "1" },
    tags: { name: "bff.user" },
  });
  if (user.status !== 200) {
    throw new Error(
      `${userName} could not sign in: GET /bff/user answered ${user.status} after the login form.`,
    );
  }
  return cookies;
}

/** The request parameters of a persona's call through the BFF. */
export function asPersona(cookies, tags, extraHeaders = {}) {
  return {
    cookies,
    headers: { "X-CSRF": "1", ...extraHeaders },
    tags,
  };
}

// Each VU keeps its own device token until a minute before it expires, as the simulator's token client does.
let deviceToken = null;
let deviceTokenRenewAt = 0;

/** A client credentials token of the device simulator's client, cached in the VU. */
export function deviceAccessToken() {
  if (deviceToken !== null && Date.now() < deviceTokenRenewAt) {
    return deviceToken;
  }
  const response = http.post(
    `${realmUrl()}/protocol/openid-connect/token`,
    {
      grant_type: "client_credentials",
      client_id: "carebridge-device-simulator",
      client_secret: config.deviceClientSecret,
    },
    { tags: { name: "keycloak.token" } },
  );
  if (response.status !== 200) {
    throw new Error(
      `The device client's token request answered ${response.status}.`,
    );
  }
  const body = response.json();
  deviceToken = body.access_token;
  deviceTokenRenewAt = Date.now() + (body.expires_in - 60) * 1000;
  return deviceToken;
}
