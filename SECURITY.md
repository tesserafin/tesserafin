# Security policy — Tesserafin Server

This policy covers the **`tesserafin/tesserafin`** repository: the Tesserafin
server. Tesserafin Web, the browser client, has its own policy with the same contract
and a different scope — see
[`tesserafin/tesserafin-web/SECURITY.md`](https://github.com/tesserafin/tesserafin-web/blob/main/SECURITY.md).

## 1. Supported versions

**`0.3.0`, a pre-release, is the only supported public version.** Reports about it and about the
default branch (`master`) are accepted. The builds published earlier as `1.0.0` and `1.1.0` are
unsupported and no longer available.

A fix lands on `master` and reaches users in the next published version. Older versions do not
receive it. There are no beta, nightly or long-term-support channels. The numbers are explained in
[`docs/versioning-policy.md`](./docs/versioning-policy.md).

## 2. Confidential reporting

**Use the repository's Security tab and select "Report a vulnerability" to submit a
private vulnerability report. Do not open a public issue for a suspected
vulnerability.**

That form opens a private security advisory readable only by you and the Tesserafin
maintainers. Never report a suspected vulnerability through a public issue, a public
discussion, a pasted log, an ordinary pull request, or any other public channel:
doing so discloses the problem to everyone before a fix exists.

**Ordinary bugs belong in public issues.** A crash, a rendering defect, a broken
playback path, or any other defect with no security impact is reported the normal
way, in this repository's public issue tracker — not through the private advisory
form. If you are unsure which one applies, use the private form; a maintainer will
move it to a public issue if it turns out to carry no security impact.

**No Tesserafin email address is currently advertised.** The private advisory form
above is the only confidential intake channel this project operates, and this policy
will not publish an invented or personal address in place of one. If you genuinely
cannot use the GitHub form, open a public issue that says only that — with **no**
vulnerability detail of any kind — and a maintainer will arrange another route.

Tesserafin is a fork of Jellyfin. Tesserafin issues are not upstream issues: do not
route Tesserafin vulnerability reports to the Jellyfin project's security or support
channels, and do not assume any upstream security promise, response time or contact
applies here.

## 3. Response expectations

These are **targets, not guarantees**. Tesserafin is maintained by volunteers and
makes no contractual commitment of anyone's time.

| Stage | Target |
| --- | --- |
| Acknowledgement that the report was received | within **7 calendar days** |
| Initial assessment, or a request for more information | within **14 calendar days** |
| Coordinated updates while investigation or remediation continues | at a cadence agreed with the reporter |
| Disclosure timing | agreed with the reporter when practical |

If a target is missed, the report is not dismissed — it is late. Nothing in this
section creates an entitlement to a fix, a timeline, or a specific outcome.

## 4. What to include in a report

* The **affected repository and component** — for example the API, the playback
  pipeline, the container runtime, a diagnostics endpoint, or packaging.
* The **version or exact commit**, and where relevant the container image digest, so
  the report can be reproduced against the same artifact.
* **Reproducible steps**, in the smallest form that still triggers the problem.
* The **impact**: what an attacker gains, and what precondition or privilege level
  they need to start from.
* **Minimal proof** — the least evidence that demonstrates the issue.

Do **not** include live credentials, API keys, session tokens, access tokens,
production data, or personal data belonging to anyone other than yourself. If a
report cannot be made without such a value, say so in the private advisory and wait
for a maintainer to arrange a safe transfer — never send it through a public one.

## 5. Coordinated disclosure and researcher conduct

* Allow the maintainers **reasonable time to investigate and patch** before publishing
  any detail. Timing is agreed with the reporter where practical.
* Test only against instances you own or are explicitly authorised to test.
* **Avoid destructive testing**: no data deletion or corruption, no persistence or
  backdoors, no denial of service or other service disruption, no lateral movement,
  and no access to data belonging to unrelated users.
* Stop at the point where the vulnerability is demonstrated. Do not extract more data
  than the minimum needed to prove it.
* **There is no bug-bounty programme and no reward, payment or recognition is
  promised**, unless a future written programme published by the project says
  otherwise.

## 6. Diagnostics and privacy

The server collects no diagnostics on its own and sends nothing to the project. Logs stay on the
server.

* **Reporters must redact before sharing evidence**: remove tokens, API keys, session
  identifiers, user and device identifiers, absolute filesystem paths, internal
  hostnames and network addresses, and any media metadata you do not intend to
  disclose. Log retention on a deployed instance is the operator's responsibility.

## 7. Scope of this policy

**In scope for this repository:**

* the HTTP API and its authentication and authorisation surfaces;
* playback — session lifecycle, stream and transcode paths, media delivery;
* the container image and its runtime, including startup, permissions and volume
  handling;
* server-side diagnostics, such as the remote-access diagnostics API;
* packaging and distribution of the server artifacts.

**Out of scope here** (report against the correct repository instead):

* the browser client, its session handling and its bundled assets — see
  [Tesserafin Web's policy](https://github.com/tesserafin/tesserafin-web/blob/main/SECURITY.md);
* upstream Jellyfin code as shipped by upstream, and upstream infrastructure;
* findings that require a privilege level the attacker is already assumed to hold
  legitimately, unless the report shows a privilege boundary being crossed;
* missing hardening with no demonstrated impact, and automated scanner output with no
  reproduction.

Automated analysis is not a substitute for this policy, and this policy is not a
substitute for it. Since 2026-08-01, CodeQL runs the `security-extended` suite on this
repository automatically — on every pull request, on every push to `master`, and
weekly — and `master` is a protected branch whose required status checks include it.

What is **not** finished is the finding inventory those analyses produced. Alerts
remain open, they are classified by owner rather than dismissed, and some of them need
a product-level security decision this project has not yet taken. That work is tracked
in [#185](https://github.com/tesserafin/tesserafin/issues/185). Do not read a
green pipeline as "no known issues".
