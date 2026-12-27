# Testing between two devboxes

Two one-box devboxes stand for two environments: the tool runs on one of them, **A**, and reaches the other, **B**, on another
port. No devbox is renamed. It tests what a single one cannot: two databases, and D365 itself refusing an import. It does not
test the sign-in to an environment in the cloud.

A devbox with an address of its own (`...cloudax.dynamics.com`) needs none of this: add it to the tool as it is.

## Set up

On **B**:

1. Take a checkpoint of the machine, or accept that the test configurations stay until you delete them.
2. Install SOG_ER ([how](../README.md#2-the-sog_er-model-in-each-environment)).
3. Its Entra application needs the desktop redirect URIs ([which](../README.md#sign-in)). When it is the one of A, it has
   them already. Your account must be a user of its D365.
4. Note its IP address (`ipconfig`), and the thumbprint of its certificate, in PowerShell as administrator:

```powershell
(Get-WebBinding -Name AOSService -Protocol https).certificateHash
```

On **A**, in PowerShell as administrator, send a local port to B:

```powershell
netsh interface portproxy add v4tov4 listenaddress=127.0.0.1 listenport=8443 connectaddress=<IP of B> connectport=443
```

Then make A trust the certificate of B, unless they share it: on B, export it without its private key (`certlm.msc`, *Personal*, the
certificate with the thumbprint you noted), and import the file on A under *Trusted Root Certification Authorities*. When the address
of B changes, run the command again.

This is for services only. The pages of D365 do not work on that port: the browser returns from the sign-in to the address without it.

In the tool, for each devbox, **Add environment**, paste the address, **Detect**, then **Connect**:

| Environment | Address |
|---|---|
| A | `https://usnconeboxax1aos.cloud.onebox.dynamics.com` |
| B | `https://usnconeboxax1aos.cloud.onebox.dynamics.com:8443` |

When B is in another directory than A, add it under a client of its own.

## Prepare the configurations

In D365 on A, *Organization administration > Electronic reporting > Configurations*, with an active configuration provider:

1. Create the model `TWOBOX model`, and complete its version 1.
2. Create `TWOBOX child`, a model derived from `TWOBOX model`, and complete its version 1.
3. Create the model `TWOBOX refused`. On its draft, *Prerequisites > Edit > New*: any name, type *Product*, version `99.0`.
   Complete its version 1.
4. Create `TWOBOX refused child`, a model derived from `TWOBOX refused`, and complete its version 1.

In D365 on B, on the same page, *User parameters*: *Skip product updates and version prerequisite check during import* must be **No**.

Then **Sync** both environments in the tool. To see only these, add a filter on the name: `TWOBOX*`.

## Checklist

In order: each test starts from the result of the one before. *Check* and *Import* are on the page **Import** of the target.
**Untick all** between two tests, and **Sync** A after each change made there.

| # | Do | Expect | OK |
|---|---|---|---|
| 1 | Connect B, and compare *Application build* and *User there* with D365 on B | They are those of B, not of A | |
| 2 | Tick `TWOBOX child` 1 on A, *Check* on B | Blocked: *Based on TWOBOX model..., which is not there* | |
| 3 | Tick `TWOBOX model` 1 as well, *Check* | Both ready, the model first, *New in the environment* | |
| 4 | *Import* | 2 of 2 imported. D365 on B shows both, with a draft 2 of each | |
| 5 | *Check* again | Both *Already there*, nothing to import | |
| 6 | **Compare** `TWOBOX model` 1 of A with the one of B | No difference | |
| 7 | On B, change the description of the draft 2 of `TWOBOX model`. On A, complete a version 2 of it. Tick it, *Check* | Ready: *Deletes the draft 2, last modified...*, with the right date and user | |
| 8 | Before importing, change that draft on B once more, then *Import* | Nothing imported: *B changed since the check* | |
| 9 | *Import* again | The confirmation names the draft. Afterwards version 2 on B is the one of A, and the change made on B is gone | |
| 10 | Complete a version 3 of `TWOBOX model` on A, and another one on B. Tick the one of A, *Check* | Blocked: *another version with this number* | |
| 11 | Tick `TWOBOX refused` 1 and `TWOBOX refused child` 1, *Check*, then *Import* | Both ready, since the check does not look at the product version. Then the first one *Failed*, with the message of D365: *The prerequisite for Application ... is not satisfied*. The second is *Skipped*. Neither is on B | |
| 12 | Tick a format of your own that B does not have, its model and its mapping, *Check*, then *Import* | The order is model, mapping, format. The format runs on B | |
| 13 | On the connection page of B, tick *Production* | *Import* is refused, until *Allow imports* is ticked too | |
| 14 | The other way: tick a version on B that A does not have, *Check* on A | Ready, *From* names B | |
| 15 | Remove the port (see *Clean up*), then *Sync* B | An error that says B cannot be reached. The list of the last *Sync* stays | |

**Open log** on B lists the imports of tests 4, 9, 11 and 12, and nothing else.

## Clean up

- In D365, on both: delete the `TWOBOX` configurations, the derived ones first, or go back to the checkpoint.
- On A: `netsh interface portproxy delete v4tov4 listenaddress=127.0.0.1 listenport=8443`, and delete the certificate of B from the
  trusted roots.
- In the tool: remove the environment B.
