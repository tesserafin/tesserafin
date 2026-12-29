# Remote access

By default, the server answers the devices of the home only. An administrator allows the others in the dashboard,
under **Networking**. From outside, the server answers over HTTPS only. At home, HTTP stays.

There are three ways. Choose the first one that fits.

## 1. A private network (Tailscale)

Install Tailscale on the server and on each device. No port of the router is open, and nothing changes in Tesserafin:
its devices count as devices of the home, at the address that Tailscale gives to the server and the port 8096.

In a container on a bridge network, the server does not see Tailscale. Write `100.64.0.0/10` with your own network,
such as `192.168.1.0/24, 100.64.0.0/10`, in **Home network** (expert mode).

## 2. An open port, with the certificate of the server

1. Turn on **Allow access from outside your home**.
2. In the router, send the port **443** (TCP) to the server, port **8920**. The Compose file publishes it, under the
   number of `TESSERAFIN_HTTPS_PORT` when 8920 is taken. With `docker run`, add `-p 8920:8920`.
3. Wait for the page to show the address. It works from everywhere.

The server gets a free certificate from [Let's Encrypt](https://letsencrypt.org) and renews it. To give it, Let's
Encrypt connects to the port 443 of the home from several places: when the page shows the address, the port is open.

Without a domain, the certificate is for the address of the home on the Internet and lasts six days. If the provider
changes this address, the server asks for another certificate. With a domain that leads to the home, write it in the
page: the address stays the same.

What leaves the server:

- to Let's Encrypt, the domain or the address. Certificates are public, so anybody can
  [read the name](https://letsencrypt.org/docs/ct-logs/);
- without a domain, one request each hour to `api.ipify.org`, which answers with the address of the home. A server that
  has a public address of its own does not ask.

| The page says | What to do |
| --- | --- |
| Nothing answers on port 443 | Check the rule in the router. Some providers share one address between several homes: then no port can be opened. Ask them for an address of your own, or use Tailscale. |
| Another device answers on port 443 | The rule leads to another device, or to the page of the router itself. |
| The domain leads nowhere | Create an `A` record with the address of the home. It can take an hour. |
| Another program uses the port | Choose another HTTPS port (expert mode), and restart the server. |

## 3. A reverse proxy

If a proxy such as Caddy, nginx or Traefik has the certificate already:

1. Turn on **Allow access from outside your home**.
2. Write the address of the proxy in **Reverse proxies** (expert mode), and restart the server. Until then, the
   server refuses the visitors from outside that come through the proxy, and its log gives the address to write.
3. The proxy must send `X-Forwarded-For` and `X-Forwarded-Proto`. Caddy and Traefik do. In nginx:

   ```nginx
   location / {
       proxy_pass http://192.168.1.20:8096;
       proxy_set_header Host $host;
       proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
       proxy_set_header X-Forwarded-Proto $scheme;
       proxy_http_version 1.1;
       proxy_set_header Upgrade $http_upgrade;
       proxy_set_header Connection "upgrade";
       proxy_buffering off;
   }
   ```

## Another certificate or another authority

Expert mode takes a certificate of your own (PKCS #12, with its private key). It replaces the one of Let's Encrypt.

`TESSERAFIN_CertificateAuthority` changes the authority: it is the address of an ACME directory, such as
`https://acme-staging-v02.api.letsencrypt.org/directory` for tests. The authority must accept the challenge
`tls-alpn-01`.

The account and the certificate are in the folder `https` of the data directory. The backups do not contain them: a
restored server asks for new ones.
