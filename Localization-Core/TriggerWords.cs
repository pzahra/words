using System;
using System.ComponentModel;

namespace PatTech.Localization {
	/// <summary>
	/// The pulse a live binding listens to (SPEC: Live language switching): one for each
	/// thread, keyless, carrying no text. In live mode every swap of
	/// <see cref="Words.Known"/> raises <see cref="PropertyChanged"/> for <see cref="Pulse"/>,
	/// so a multi-binding that has it as a leg beside the binding it wraps converts again,
	/// though the wrapped source did not move. The framework packages' <c>{l:Words}</c>
	/// adds the leg; an app can bind to it the same way.
	/// </summary>
	public sealed class TriggerWords : INotifyPropertyChanged, IKnowWords {
		//a thread's own: no other thread's call can move it, and it goes with its thread
		//once nothing binds to it
		[ThreadStatic]
		private static TriggerWords? mine;

		/// <summary>
		/// The calling thread's trigger, made when first asked for. Each thread has its own,
		/// so read it on the thread whose bindings listen; <see cref="Watch"/> returns the
		/// same one, registered.
		/// </summary>
		public static TriggerWords Instance => mine ??= new();

		private TriggerWords() { }

		/// <summary>How many swaps it has felt: the value a leg reads, different after every one.</summary>
		public int Pulse { get; private set; }

		/// <inheritdoc/>
		public event PropertyChangedEventHandler? PropertyChanged;

		/// <summary>
		/// Registers the calling thread's trigger with the live registry and returns it;
		/// off, it is returned unregistered and never pulses. Call it on the thread whose
		/// bindings listen: a swap pulses each thread's trigger on that thread's
		/// synchronization context, and a call from another thread, a second UI thread or
		/// a pool thread, registers that thread's own and leaves this one be.
		/// </summary>
		public static TriggerWords Watch() {
			TriggerWords trigger = Instance;
			Words.Watch(trigger);
			return trigger;
		}

		/// <summary>The dictionary was swapped: pulse.</summary>
		public void Refresh() {
			Pulse++;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Pulse)));
		}
	}
}
