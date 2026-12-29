# Wallow Auth and public homepage review

The team reviewed the React routes, layout components, navigation, responsive behavior and form state for Auth and the public homepage. The fixes preserve the existing brand, theme, page structure and authentication protocol.

## Auth

| Priority | What users experienced | Change | Regression coverage |
| --- | --- | --- | --- |
| High | Sign in from registration or an invalid invitation could leave an Auth installation mounted at `/auth`. | Both links use the shared base-path helper. Registration retains the encoded return destination. | `prefixed-sign-in.test.tsx` simulates a prefixed deployment. |
| High | A pending login could return an error after the user switched methods. Returning to Magic link could redeem an already failed token again. | The login shell keeps the current method active during a request. It consumes the initial token once per visit and shows progress during verification. | Delayed password failure, method switching and failed-token round trips in the login component tests. |
| Medium | Returning from Forgot password lost the application that requested sign-in. | Carry an accepted return URL through cancellation, including after requesting an email. After a password reset, tell the user how to resume their original app. | Recovery tests cover encoded destinations, missing context and rejected return URLs. |
| Medium | A mistyped address left users stuck after requesting a code or magic link. | Users can correct their email and request another message. Focus moves to the next step, then back to the input on restart. | OTP and magic-link component tests cover restart and focus. |
| Medium | The manual MFA key and method tabs had insufficient space on narrow phones. An absent QR code still had scan instructions. | Wrap the displayed key, preserve its value, condition the QR instruction and reduce tab padding on small screens. | Chromium checks at 320 CSS pixels with a full-length manual key. |
| Medium | Navigation focused the brand on each page. Page titles did not distinguish tasks and login methods lacked a group label. | Add a main landmark, task titles and an accessible tab label. Focus the heading in the main content on client-side navigation. | Auth route tests, transaction branding tests and the shared focus component test. |

The recovery link only carries a validated destination within the same browser flow. Email tokens and reset links retain the existing server contract. Reopening the original app after a completed reset starts a new sign-in transaction.

## Public homepage

| Priority | What users experienced | Change | Regression coverage |
| --- | --- | --- | --- |
| High | At 320 px the page was 376 px wide, clipping 56 px of Get Started. The brand and Features overlapped through 430 px even when the page did not scroll horizontally. | Let navigation links occupy a second row on narrow screens. Keep the home link and primary action together. | Playwright checks focused button visibility, document width and actual text bounds at 320, 375, 390, 430, 667, 768 and 1440 px. |
| Medium | The footer described the project as MIT licensed. | Match the Apache 2.0 license in the repository. | Public layout test. |
| Medium | The quick start used placeholder clone instructions and commands that fail in the repository root. | State the prerequisites and show the workspace install, infrastructure and backend commands from the README. | Landing page component test. |
| Low | The first link was announced as “Wallow Wallow.” | Treat the logo beside the visible name as decorative. | Exact accessible-name assertion for the home link. |

## How to verify

Use the [E2E testing guide](testing-e2e.md) to run a disposable stack. The first-run project creates its own local administrator. The runner then reconciles seeded roles, runs the public web checks and drives the authenticated cross-app journeys. Direct registration tests against a developer server stub the final credential creation unless the runner marks the stack disposable.

The browser checks use Chromium. Keyboard and accessible-name assertions do not substitute for a screen-reader session. The prefixed links have component coverage, while the container stack exercises root-mounted Auth.
