# Worker seccomp profile

`worker-bwrap.json` is Docker's default seccomp profile plus one rule that allows
`clone`, `unshare`, `mount`, `umount2` and `pivot_root` without `CAP_SYS_ADMIN`.
The default profile allows them only for containers with `CAP_SYS_ADMIN`; bwrap needs
them to create user/PID/mount namespaces as a non-root user (spec §6.3).
Each of the five is required: without it bwrap fails at namespace creation, the user
namespace, making `/` a slave mount, unmounting the old root or `pivot_root`.

Source: https://github.com/moby/profiles/blob/8c7b0d245fcc96dcb12ded02e1c2a976933cda90/seccomp/default.json

Regenerate after a Docker upgrade:

```bash
curl -sfL https://raw.githubusercontent.com/moby/profiles/main/seccomp/default.json \
  | jq '.syscalls += [{
      "names": ["clone", "unshare", "mount", "umount2", "pivot_root"],
      "action": "SCMP_ACT_ALLOW",
      "comment": "TaskFlow worker: bwrap creates user/PID/mount namespaces and pivots into a new root without CAP_SYS_ADMIN (spec 6.3)"
    }]' > deploy/compose/seccomp/worker-bwrap.json
```
