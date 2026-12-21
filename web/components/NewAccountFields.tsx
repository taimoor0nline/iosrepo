import { Field } from "./Ui";

export function NewAccountFields({
  username,
  displayName,
  setUsername,
  setDisplayName,
}: {
  username: string;
  displayName: string;
  setUsername: (value: string) => void;
  setDisplayName: (value: string) => void;
}) {
  return (
    <>
      <Field label="Username">
        <input
          required
          minLength={3}
          maxLength={100}
          pattern="[a-zA-Z0-9._@\-]+"
          autoComplete="off"
          value={username}
          onChange={(e) => setUsername(e.target.value)}
        />
      </Field>
      <Field label="Display name">
        <input
          required
          maxLength={200}
          pattern=".*\S.*"
          value={displayName}
          onChange={(e) => setDisplayName(e.target.value)}
        />
      </Field>
    </>
  );
}

export function NewPasswordFields({
  password,
  confirmation,
  setPassword,
  setConfirmation,
}: {
  password: string;
  confirmation: string;
  setPassword: (value: string) => void;
  setConfirmation: (value: string) => void;
}) {
  const constraints = {
    autoComplete: "new-password",
    type: "password",
    required: true,
    minLength: 15,
    maxLength: 128,
  };
  return (
    <>
      <Field label="New password (at least 15 characters)">
        <input
          {...constraints}
          value={password}
          onChange={(e) => setPassword(e.target.value)}
        />
      </Field>
      <Field label="Confirm password">
        <input
          {...constraints}
          value={confirmation}
          onChange={(e) => setConfirmation(e.target.value)}
        />
      </Field>
    </>
  );
}
