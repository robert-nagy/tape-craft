// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ProfileMenu } from '../src/features/top-bar/ProfileMenu';

afterEach(cleanup);

function setUp(name = 'Ada', pictureUrl: string | null = null) {
  const logOut = vi.fn();
  const remove = vi.fn();
  const { container } = render(
    <ProfileMenu name={name} pictureUrl={pictureUrl} actions={[{ label: 'Log out', run: logOut }, { label: 'Delete my data', run: remove, dangerous: true }]} />,
  );
  return { logOut, remove, button: screen.getByRole('button'), avatar: () => container.querySelector('.avatar')! };
}

const item = (name: string) => screen.getByRole('menuitem', { name });
const press = (key: string) => fireEvent.keyDown(document.activeElement!, { key });

describe('ProfileMenu', () => {
  it('AC-2: opens on a click and closes on the next, or on a click elsewhere', () => {
    const { button } = setUp();
    expect(button.getAttribute('aria-expanded')).toBe('false');
    fireEvent.click(button);
    expect(button.getAttribute('aria-expanded')).toBe('true');
    expect(screen.getAllByRole('menuitem').map((entry) => entry.textContent)).toEqual(['Log out', 'Delete my data']);
    fireEvent.click(button);
    expect(screen.queryByRole('menu')).toBeNull();

    fireEvent.click(button);
    fireEvent.pointerDown(item('Log out'));
    expect(screen.queryByRole('menu')).not.toBeNull();
    fireEvent.pointerDown(document.body);
    expect(screen.queryByRole('menu')).toBeNull();
  });

  it('works with the keyboard alone', () => {
    const { button, remove, logOut } = setUp();
    button.focus();
    press('ArrowDown');
    expect(document.activeElement).toBe(item('Log out'));
    press('ArrowDown');
    expect(document.activeElement).toBe(item('Delete my data'));
    press('ArrowDown');
    expect(document.activeElement).toBe(item('Log out'));
    press('ArrowUp');
    expect(document.activeElement).toBe(item('Delete my data'));
    press('Home');
    expect(document.activeElement).toBe(item('Log out'));
    press('End');
    expect(document.activeElement).toBe(item('Delete my data'));

    press('Escape');
    expect(screen.queryByRole('menu')).toBeNull();
    expect(document.activeElement).toBe(button);

    press('ArrowDown');
    press('Tab');
    expect(screen.queryByRole('menu')).toBeNull();
    expect([remove.mock.calls.length, logOut.mock.calls.length]).toEqual([0, 0]);
  });

  it('gives the focus back to the button before it runs an action', () => {
    const { button, remove } = setUp();
    remove.mockImplementation(() => expect(document.activeElement).toBe(button));
    fireEvent.click(button);
    fireEvent.click(item('Delete my data'));
    expect(remove).toHaveBeenCalledTimes(1);
    expect(screen.queryByRole('menu')).toBeNull();
  });

  it('AC-3: shows the picture, or the first letter when it cannot be loaded', () => {
    const { avatar } = setUp('ada', 'https://i.scdn.co/image/ada');
    expect(avatar().getAttribute('src')).toBe('https://i.scdn.co/image/ada');
    fireEvent.error(avatar());
    expect(avatar().textContent).toBe('A');
  });

  it.each([
    ['ada', 'A'],
    [' émile', 'É'],
    ['🎧 fan', '🎧'],
    ['', '?'],
  ])('AC-3: shows the initial of “%s” without a picture', (name, initial) => {
    expect(setUp(name).avatar().textContent).toBe(initial);
  });
});
