using System;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        // Both Studio and the validated FreeCAD catalogue document use these
        // notes. Never infer a function for imported CAD or an art mesh.
        internal string DescribePiece(int index,string title,bool surface)
        {
            var part=Parts[index];
            if(!surface)
            {
                var key=Regex.Replace(part.Name.ToLowerInvariant(),@" \d+$","");
                var common=Regex.Replace(key,@"^(?:(?:left|right|port|starboard|inner|outer|upper|lower|front|rear|top|bottom) )+","");
                string detail=SpecificPurpose(title,common)??PartPurpose(key)??PartPurpose(common)??StandardPurpose(common);
                if(detail!=null)return detail;
            }

            // The component's own vertices are available even for a group
            // with no verified name. Report its real bounds in the model.
            var low=new Vector3(float.PositiveInfinity);
            var high=new Vector3(float.NegativeInfinity);
            foreach(var t in part.Faces)
            {
                var a=Original[t.A];var b=Original[t.B];var c=Original[t.C];
                low=Vector3.Min(low,Vector3.Min(a,Vector3.Min(b,c)));
                high=Vector3.Max(high,Vector3.Max(a,Vector3.Max(b,c)));
            }
            var size=high-low;
            if(surface)
            {
                double proportion=100.0*Math.Max(size.X,Math.Max(size.Y,size.Z))/Math.Max(.0001f,Math.Max(Dimensions.X,Math.Max(Dimensions.Y,Dimensions.Z)));
                return Parts.Length==1?"This model has a single mesh. Rotate it to see the outline from another angle.":
                    "The longest side of this group's bounding box is "+proportion.ToString("0.#",CultureInfo.InvariantCulture)+"% of the longest side of the whole model. Its real dimensions are unknown.";
            }
            return "In this model, the "+part.Name.ToLowerInvariant()+" fits inside a "+
                String.Format(CultureInfo.InvariantCulture,"{0:0.##} × {1:0.##} × {2:0.##} mm",size.X,size.Y,size.Z)+
                " box in the assembled view. Isolate it to see the outline.";
        }

        private static string SpecificPurpose(string title,string label)
        {
            if(label=="piston"||label=="pistons")
            {
                if(title.StartsWith("Brake calliper",StringComparison.OrdinalIgnoreCase))
                    return "Hydraulic pressure pushes the piston towards the pad, clamping the disc.";
                if(title.StartsWith("Shock absorber",StringComparison.OrdinalIgnoreCase)||title.StartsWith("Oleo",StringComparison.OrdinalIgnoreCase))
                    return "The moving piston displaces fluid through a restriction, resisting sudden movement.";
                if(title.StartsWith("Hydraulic",StringComparison.OrdinalIgnoreCase))
                    return "Pressure acting on the piston produces a linear force at the rod.";
                return "Pressure acts on the piston crown. The connecting rod transfers the resulting force to the crankshaft.";
            }
            if(label=="runner")
                return title.StartsWith("Exhaust",StringComparison.OrdinalIgnoreCase)?
                    "Each runner carries gases from a cylinder to the common exhaust passage.":
                    "The runner supports the seat as it slides along its mounting rail.";
            if(label=="rotor"||label=="stator")
            {
                if(Regex.IsMatch(title,@"(?i)^(?:aeroplane engine|turbojet|turboprop|axial compressor|ducted fan)\b"))
                    return label=="stator"?"These stationary vanes redirect the air for the next compressor row.":
                        "These blades rotate with the shaft and add energy to the airflow.";
                if(title.StartsWith("Alternator",StringComparison.OrdinalIgnoreCase))return label=="rotor"?
                    "The shaft turns the magnetic rotor inside the stator.":"The changing magnetic field induces voltage in these stationary windings.";
                if(title.StartsWith("Lawn mower",StringComparison.OrdinalIgnoreCase))return "The rotor turns the cutter inside the deck.";
                if(title.StartsWith("Torque converter",StringComparison.OrdinalIgnoreCase))return "The stator redirects returning fluid towards the impeller.";
                if(title.StartsWith("Aircraft brake",StringComparison.OrdinalIgnoreCase)&&label=="stator")
                    return "The stationary plate reacts braking torque while friction slows the neighbouring rotors.";
                return "The rotating disc turns with the wheel. Friction against the stationary material slows it down.";
            }
            if(label=="core"&&title.StartsWith("Airliner",StringComparison.OrdinalIgnoreCase))
                return "The compressor, combustor and turbine sit along this axis inside the engine.";
            if(label=="nozzle"&&title.StartsWith("3D printer",StringComparison.OrdinalIgnoreCase))
                return "Heated plastic leaves through the small opening to form a line of material on the print.";
            return null;
        }

        private static string StandardPurpose(string label)
        {
            switch(label)
            {
                case "wing": case "main wing":return "The wing creates most of the lift in forward flight. Its loads pass through the root into the fuselage.";
                case "winglet":return "The upturned tip changes the flow around the wing tip to reduce induced drag.";
                case "tailplane": case "horizontal stabiliser":return "The tailplane contributes to pitch stability. The elevator changes its effect.";
                case "aileron":return "Ailerons move in opposite directions on the two wings to roll the aircraft.";
                case "rudder":return "A rudder changes direction by deflecting the flow passing the tail or stern.";
                case "elevator":return "The elevator changes the tail force, pitching the nose up or down.";
                case "flap":return "Extending a trailing-edge flap changes wing camber and increases lift and drag for low-speed flight.";
                case "slat":return "The forward slat creates a slot that can help flow stay attached over the wing at a high angle of attack.";
                case "pylon":return "This links the engine and wing. It transmits the engine's weight, thrust and other loads to the airframe.";
                case "nacelle":return "The outer enclosure streamlines the machinery inside it and provides access for inspection.";
                case "fan disk": case "fan disc":return "The disc holds the fan blades and transfers torque from the shaft to the fan.";
                case "nose cone":return "This fairing gives the front of the assembly a smooth shape in the oncoming flow.";
                case "tail cone":return "The tapered aft section closes the body and smooths the transition to the wake.";
                case "cabin floor":return "The floor spreads loads from seats, people and equipment into the supporting airframe.";
                case "spar":return "The spar runs along the span and resists bending. The web between its caps carries shear.";
                case "rib":return "Each rib stiffens the surrounding structure and helps keep the intended cross-section.";
                case "skin":return "The skin gives the structure its outer shape. When stressed, it also carries loads through its attachments.";
                case "stringer":return "A long, narrow stiffener supports the skin between frames and helps resist buckling.";
                case "stringer flange": case "flange":return "The projecting edge provides a wider surface for fastening or supporting a neighbouring part.";
                case "stiffener":return "This reinforcement makes the panel harder to bend without thickening the entire sheet.";
                case "frame":return "The frame maintains the cross-section and passes loads to its neighbouring supports.";
                case "web":return "The thin central wall connects the edges of a section and carries shear between them.";
                case "bulkhead":return "A transverse wall separates compartments and stiffens the surrounding shell.";
                case "splitter":return "The leading edge divides the fan discharge between the engine core and the bypass duct.";
                case "booster":return "The low-pressure compressor starts to compress the air entering the core.";
                case "forward bearing": case "aft bearing":return "This bearing supports the rotating spindle and keeps it aligned with the engine centreline.";
                case "bypass guide vanes":return "Stationary blades turn the fan discharge towards the rear, taking swirl out of the bypass stream.";
                case "compressor casing":return "The housing surrounds the compressor blades and forms the outside of the narrowing air passage.";
                case "diffuser":return "The diffuser slows the compressed air before it enters the combustor, recovering static pressure.";
                case "fuel manifold":return "This ring distributes fuel to the nozzles around the combustion chamber.";
                case "fuel nozzles":return "The nozzles disperse fuel into the air at several points around the combustor.";
                case "turbine guide vanes":return "Fixed passages direct the hot gases onto the first turbine rotor.";
                case "high pressure turbine":return "The first turbine extracts power from the hot gas to drive the high-pressure compressor.";
                case "low pressure turbine":return "The second turbine extracts more power from the gas and drives the low-pressure shaft.";
                case "exhaust nozzle":return "The narrowing outlet accelerates the core flow to produce thrust.";
                case "bypass struts": case "bypass strut":return "The support crosses the bypass duct and locates the core relative to the outer casing.";
                case "bypass duct":return "This carries air from the fan around the hot engine core. That stream contributes much of a high-bypass engine's thrust.";
                case "inlet lip":return "A rounded lip guides air into the intake across a range of flow directions.";
                case "inlet guard":return "The guard keeps larger objects away from the rotating parts while allowing air to enter.";
                case "shroud": case "fan casing": case "casing":return "The casing surrounds the rotating assembly. The gap to the blade tips matters for efficiency.";
                case "compressor rotor": case "compressor stage": case "compressor wheel":return "The moving blades add energy to the air, increasing its pressure as it passes through the compressor.";
                case "compressor drive":return "The shaft brings torque from the turbine to the moving compressor stages.";
                case "guide vanes": case "stator vanes": case "stator ring":return "These blades stay fixed. They redirect the flow so it meets the next rotating row at the intended angle.";
                case "fuel nozzle": case "injector nozzle":return "The nozzle meters and disperses fuel so it can mix with the air.";
                case "combustor": case "combustion chamber":return "Fuel burns in compressed air here. The expanding hot gas then flows towards the turbine.";
                case "combustor liner": case "flame tube":return "This hot inner wall guides combustion gases. Cooling air helps protect the outer structure.";
                case "turbine rotor": case "turbine wheel":return "The flowing gas turns this row of blades. The shaft carries the resulting torque to the driven equipment.";
                case "blade wheel": case "impeller":return "Rotating blades exchange energy with the passing fluid. The hub couples those blades to the shaft.";
                case "hub lock":return "The lock restrains the hub along its shaft so it cannot slide out of position.";
                case "spinner":return "The smooth cap guides air around the centre of the rotor and into the blade passages.";
                case "pitch link":return "The link transfers a control movement to the blade grip, changing the blade angle.";
                case "sliding strut":return "A telescoping member allows the wheel assembly to move as the landing gear absorbs a load.";
                case "strut":return "The strut carries load along its length and locates adjoining components.";
                case "nose gear": case "main gear":return "The wheels and struts support the aircraft on the ground and absorb landing loads.";
                case "windscreen":return "Glazing protects the occupants from the moving air while preserving the forward view.";
                case "glazing":return "The transparent panels close the openings without obstructing the view.";
                case "sill":return "The lower edge reinforces the opening and supports the panel above it.";
                case "cockpit": case "flight deck":return "The flight deck houses the crew, controls and instruments used to fly the aircraft.";
                case "static port":return "The opening senses the surrounding static air pressure for the flight instruments.";
                case "pitot tube":return "The forward-facing opening senses total pressure. Comparing it with static pressure helps determine airspeed.";
                case "antenna": case "aerial":return "This converts an electrical signal into a radio wave, or a received wave into an electrical signal.";
                case "solar array": case "array":return "These photovoltaic cells turn incident light into electrical power for the spacecraft.";
                case "service module":return "The central module carries the support equipment the payload depends on.";
                case "instrument deck":return "Scientific or communication instruments attach to this structural platform.";
                case "antenna hub":return "The central mount supports the reflector and joins it to the spacecraft.";
                case "landing light":return "This directed light illuminates the surface ahead of the aircraft near the ground.";
                case "navigation light":return "This light helps a distant observer determine the aircraft's orientation.";
                case "floor pan":return "The floor panel joins the lower body structure and supports the passenger compartment.";
                case "passenger cell":return "The cabin structure surrounds the occupants. The adjacent members carry loads around its openings.";
                case "roof":return "The upper body panel closes the cabin and joins the side frames.";
                case "boot lid":return "The hinged rear panel opens to give access to the luggage compartment.";
                case "wheel arches":return "The shaped panels leave room for the wheels to turn and move with the suspension.";
                case "grille and trim":return "The slats frame the front opening. The lower trim and rear plate holder detach with them in this study.";
                case "bumper":return "The bumper assembly manages minor impacts at the end of the body.";
                case "crossmember":return "The transverse beam ties the two sides together, sharing loads between them.";
                case "wheel":return "The wheel carries the tyre and transfers load and torque between the hub and the road.";
                case "rim":return "The rim supports the two tyre beads. Its centre attaches to the hub through spokes or a disc.";
                case "spoke":return "Each spoke connects the rim to the hub and helps transfer load between them.";
                case "axle":return "The axle locates a wheel or other rotating part and carries load to the supports.";
                case "wheel hub": case "mounting hub":return "The central mounting registers the rotating part on the shaft or bearing.";
                case "drive shaft":return "The rotating shaft transfers torque between the driving and driven components.";
                case "engine":return "The engine converts energy released by fuel into rotary motion for the drivetrain.";
                case "drive unit":return "In an electric car the motor and reduction gearing supply torque to the driven wheels.";
                case "fuel tank":return "The tank stores fuel and supplies it to the delivery system.";
                case "exhaust": case "exhaust pipe":return "The pipe conducts spent gases away from the engine to the exhaust outlet.";
                case "fuel pump":return "The pump supplies fuel from the tank to the engine's fuel system.";
                case "fuel rail":return "The rail distributes pressurised fuel to the injectors.";
                case "connecting rod": case "connecting rods":return "The rod couples a reciprocating piston to an offset crankpin so the shaft can rotate.";
                case "connecting cap": case "bearing cap":return "The cap closes the split bearing housing around its journal.";
                case "crank throws":return "The offset journals give the connecting rods leverage to turn the crankshaft.";
                case "crankcase":return "The case supports the crankshaft bearings and surrounds the moving crank assembly.";
                case "cylinder liners": case "cylinder liner":return "The liner forms the running surface for the piston and rings inside the block.";
                case "piston rings": case "compression ring":return "The ring seals the gap between piston and cylinder wall as the piston moves.";
                case "oil sump": case "sump": case "oil pan":return "The pan below the crankcase collects returning lubricant so it can recirculate.";
                case "camshaft":return "Each cam profile times and controls valve movement as the shaft turns.";
                case "cam cover": case "rocker cover":return "The cover closes the valve gear compartment and helps retain lubricating oil.";
                case "timing pulley": case "timing sprocket":return "The timing drive uses this wheel to keep the valve gear in step with the crank.";
                case "timing belt": case "timing chain":return "This drive synchronises the crankshaft and camshaft so the valves move at the correct time.";
                case "flywheel":return "The rotating mass stores kinetic energy and smooths speed changes between power strokes.";
                case "cam sprocket":return "This toothed wheel transmits the timing drive to the camshaft, synchronising valve movement with the crank.";
                case "cover ribs":return "Raised strips stiffen the cover and increase its exposed surface.";
                case "exhaust runners":return "Each branch takes spent gases from one cylinder to the exhaust collector.";
                case "exhaust collector":return "The exhaust branches join here before the gas travels down the exhaust pipe.";
                case "intake runners":return "These passages feed air from the common intake chamber to individual cylinders.";
                case "intake plenum":return "This shared air chamber distributes the incoming air between the cylinder runners.";
                case "throttle body":return "A valve in the inlet regulates the air passing into the intake manifold.";
                case "sprocket bolts": case "pulley bolts":return "The fasteners clamp the wheel to its drive hub.";
                case "spark plugs": case "spark plug":return "A spark crosses a small gap to ignite the mixture in a spark-ignition engine.";
                case "intake valve": case "inlet valve":return "The valve opens to admit the fresh charge and closes to seal the cylinder.";
                case "exhaust valve":return "The valve opens to release burnt gases from the cylinder.";
                case "diaphragm":return "This flexible membrane deflects under a force or pressure difference.";
                case "tensioner":return "It takes up slack to keep the belt or chain engaged as conditions change.";
                case "tube":return "This hollow passage confines flow and provides a large surface relative to its material volume.";
                case "cooling fin":return "Each fin increases the area exposed to air so heat can leave the assembly more readily.";
                case "pleat":return "Folding the filter medium adds surface area without requiring a much larger housing.";
                case "baffle":return "The partition redirects flow or waves through the surrounding enclosure.";
                case "calliper bridge":return "The bridge joins the two sides of the calliper across the disc, reacting the clamping force.";
                case "pad": case "friction lining":return "The friction surface presses on the moving part and converts some of its energy into heat.";
                case "brake disc": case "brake rotor":return "The disc turns with the hub. The calliper presses its pads against the two braking faces.";
                case "brake shoe":return "The curved shoe pushes its friction lining against the inside of the brake drum.";
                case "coil spring":return "A coil stores energy as its length changes and pushes back when the load is removed.";
                case "spring": case "return spring":return "The spring stores energy when deformed and tends to return the moving part to its starting position.";
                case "damper":return "The damper opposes rapid movement, reducing repeated bouncing after the spring deflects.";
                case "rack":return "The rack supports the dishes while leaving gaps for water to circulate.";
                case "pinion": case "pinion gear":return "The smaller toothed wheel engages a mating gear or rack to pass on motion.";
                case "ring gear":return "A large circular row of teeth receives or delivers torque through its mating gear.";
                case "joint":return "A joint locates the connected pieces while allowing the designed movement between them.";
                case "ball stud":return "The spherical end pivots in a socket, allowing the linkage to change angle as it moves.";
                case "tie rod": case "track rod":return "The steering link moves the wheel carrier as the rack slides.";
                case "cell module":return "A module groups individual cells into a unit that can be mounted and connected as part of a larger pack.";
                case "busbar":return "This conductor joins terminals along a low-resistance path for current.";
                case "headlamp": case "headlight":return "The light source and optics direct light along the road.";
                case "reflector":return "This surface redirects incident light or other waves towards the intended direction.";
                case "lens":return "The shape of this transparent element redirects light.";
                case "light module":return "The emitter and its mounting form a replaceable or separately assembled light source.";
                case "bezel":return "The trim ring finishes the opening around the instrument, display or lamp.";
                case "bearing": case "ball bearing":return "The bearing supports a moving shaft or wheel while allowing relative motion with low friction.";
                case "bush": case "bushing":return "A replaceable sleeve locates the moving part and gives it a surface to run against.";
                case "pin":return "The pin aligns connected components or provides an axis around which a joint can turn.";
                case "hinge":return "The knuckles and pin let one part swing relative to the other about a fixed axis.";
                case "seal":return "The seal closes a gap to limit leakage or keep contaminants out.";
                case "gasket":return "Compressed between mating surfaces, the gasket fills small irregularities in the joint.";
                case "end cap": case "cap":return "This closes the end of the assembly, keeping the internal components contained or protected.";
                case "cover":return "The removable panel shields the parts beneath it and provides access for inspection.";
                case "body": case "shell": case "case": case "housing":return "The enclosure holds components in position and protects them from outside contact.";
                case "grip": case "handle":return "This is the contact surface for the hand. Its position determines how the user applies force.";
                case "base": case "baseplate": case "base plate":return "The lower structure supports the rest of the assembly and provides a mounting surface.";
                case "foot": case "leg":return "The support takes the load down to the surface underneath.";
                case "rail":return "The long member supports and locates the parts attached along it.";
                case "spindle":return "This spindle provides an axis for the rotating assembly.";
                case "fixing tab":return "The tab provides a local mounting point without requiring a larger main body.";
                case "contacts": case "contact":return "Electrical current passes through the mating conducting surfaces when they touch.";
                case "power supply":return "This converts the incoming power to the regulated outputs used by the electronics.";
                case "motherboard":return "The main board carries the processor socket, memory slots and connectors that link the computer together.";
                case "mainboard tray":return "The tray locates the motherboard on mounting points inside the chassis.";
                case "processor cooler":return "The cooler draws heat from the processor and transfers it to the surrounding air or coolant.";
                case "graphics card":return "The graphics processor and its memory handle rendering and other parallel workloads.";
                case "storage":return "This holds files and programmes even when power to the computer is off.";
                case "fan":return "The rotating blades drive airflow through the surrounding enclosure.";
                case "chip": case "controller chip":return "An integrated circuit combines electronic functions on a small semiconductor die.";
                case "charging port":return "The electrical contacts bring power into the charging system.";
                case "battery": case "battery cell":return "The cell stores chemical energy and supplies electric power to the circuit.";
                case "switch plunger":return "The button bears on this small moving point to operate the switch beneath it.";
                case "glide pads":return "The low-friction pads let the mouse slide and maintain the tracking lens height.";
                case "tracking lens":return "The lens focuses light from the desk surface onto the optical sensor.";
                case "sensor chip":return "The chip converts a measured change into a signal the controller can process.";
                case "radio module":return "This circuit exchanges data with the wireless receiver.";
                case "centre spine":return "The central support sits between the two main buttons below the scroll wheel.";
                case "wheel spindle":return "The scroll wheel turns on this axis and drives the adjacent encoder.";
                case "encoder":return "The encoder converts rotation into electronic steps and direction.";
                case "switches":return "Each switch closes an electrical contact when its key moves down.";
                case "space bar stabilisers":return "The supports keep the two ends level when you press the space bar off centre.";
                case "usb socket":return "The connector takes power and data through a removable USB cable.";
                case "escape key":return "Escape usually cancels the current action or dismisses a menu.";
                case "enter key":return "Enter confirms a selection or inserts a line break, depending on the application.";
                case "space bar":return "A stabilised keycap spreads the load across the wide opening.";
                case "arrow keys":return "This inverted T cluster gives four directions for moving the cursor or selection.";
                case "home row":return "These letter keys form the resting row for touch typing.";
                case "function keys":return "The function row sends shortcuts whose effect depends on the active program.";
                case "modifier keys":return "Holding a modifier changes how other key presses are interpreted.";
                case "number row": case "letter row": case "key row":return "Pressing a key moves its switch. The controller reads which switch changed state.";
                case "button board":return "The switches on this circuit board turn a button press into a signal for the controller.";
                case "thumbstick":return "Tilting the stick provides two directional inputs. The mechanism returns towards its centre when released.";
                case "d-pad": case "d-pad rocker":return "The rocker transfers a thumb press to the directional switches beneath it.";
                case "face button":return "The button transfers a thumb press to the contact underneath.";
                case "switch":return "The switch opens or closes an electrical path when actuated.";
                case "button":return "The moving button transmits a press to the underlying switch or linkage.";
                case "heated bed":return "Heating the build surface helps the first layer stick and can limit warping as the print cools.";
                case "print sheet":return "The first layer is laid onto this surface, which separates the part from the heated bed.";
                case "lead screw":return "The helical thread turns shaft rotation into controlled linear travel.";
                case "gantry":return "The moving crossbeam carries the head across the available working width.";
                case "extruder":return "The feed mechanism pushes filament through the heated end of the print head.";
                case "filament spool":return "The reel holds a continuous supply of material for the extruder.";
                case "control screen":return "The display shows the machine state and accepts operating selections.";
                case "drive motor": case "motor":return "Electrical input produces torque at the motor shaft.";
                case "brushes": case "brush":return "The brush maintains electrical contact with a rotating conductor.";
                case "cone":return "The cone moves air as the driver vibrates, producing sound.";
                case "ear cushion": case "cushion":return "The soft contact surface distributes pressure over a wider area.";
                case "generator":return "Relative motion between a magnetic field and windings produces electrical power.";
                case "tower":return "The tower holds the rotor and generator above the ground and transfers their loads to the base.";
                case "blade":return "The blade develops an aerodynamic force in the wind. Part of that force turns the rotor.";
                case "rotor hub":return "The hub joins the blades to the rotating drive, collecting their torque.";
                case "pressure hull":return "The load-bearing shell resists the difference in pressure between the interior and the surrounding water.";
                case "propulsor":return "The rotating element moves water aft to generate forward thrust.";
                case "bow":return "The forward end parts the surrounding water as the vessel moves.";
                case "stern":return "The aft body closes the hull and carries the rear fittings.";
                case "mast":return "The upright spar supports the sails and transfers their loads into the hull.";
                case "boom":return "The boom positions the lower edge of the sail relative to the boat.";
                case "mainsail":return "The wind acting on the main sail provides a driving force.";
                case "keel":return "The submerged fin limits sideways drift and can help resist heeling.";
                case "hull":return "The buoyant shell displaces water and supports the structure above it.";
                case "deck":return "The upper surface closes the hull and carries the fittings above it.";
            }
            return null;
        }
    }
}
