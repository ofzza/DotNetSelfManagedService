# AccountTestProgram

A service that writes down which account it runs as, and which directories it can use. `RealAccountTests` installs it with each kind of account, chosen through environment variables:

| Variable                | Holds                                                          |
| ----------------------- | -------------------------------------------------------------- |
| `TEST_ACCOUNT_KIND`     | `full`, `limited`, `custom`, or `window` to only open a window |
| `TEST_ACCOUNT_NAME`     | The name of a custom account                                   |
| `TEST_ACCOUNT_PASSWORD` | Its password, which the tests make up for each run             |

It is not an example of how to choose an account. See `samples/Example` for that.
