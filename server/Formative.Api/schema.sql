-- Separate logical database: formative. Safe to re-run.
CREATE TABLE IF NOT EXISTS contact_inquiries (
  id uuid PRIMARY KEY,
  created_at timestamptz NOT NULL DEFAULT now(),
  name varchar(120) NOT NULL,
  preferred_contact varchar(10) NOT NULL CHECK (preferred_contact IN ('email','call','text','phone')),
  email varchar(254), phone varchar(32), message varchar(5000) NOT NULL
);
CREATE TABLE IF NOT EXISTS orders (
  id uuid PRIMARY KEY,
  created_at timestamptz NOT NULL DEFAULT now(),
  updated_at timestamptz NOT NULL DEFAULT now(),
  cart_hash text NOT NULL,
  items jsonb NOT NULL,
  subtotal_cents bigint NOT NULL CHECK(subtotal_cents>0),
  currency text NOT NULL DEFAULT 'usd',
  status text NOT NULL DEFAULT 'pending' CHECK(status IN ('pending','paid','failed','expired')),
  stripe_session_id text UNIQUE,
  stripe_checkout_url text,
  total_cents bigint,
  tax_cents bigint,
  shipping_cents bigint,
  customer_details jsonb,
  shipping_details jsonb,
  paid_at timestamptz
);
CREATE TABLE IF NOT EXISTS stripe_events (
  id text PRIMARY KEY,
  processed_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS orders_status_created_idx ON orders(status,created_at);
