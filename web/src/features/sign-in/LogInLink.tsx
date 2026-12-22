/** A link, not a button: logging in is a full page load that leads to Spotify. */
export function LogInLink() {
  return (
    <a className="primary" href="/auth/spotify/sign-in">
      Log in with Spotify
    </a>
  );
}
